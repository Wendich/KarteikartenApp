using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Einmalige Umstellung: Texte und Bilder der Karten wandern in die gemeinsam genutzte
/// Tabelle KarteInhalte. Gleiche Inhalte werden dabei zusammengeführt.
/// </summary>
public static class InhaltMigration
{
    public static void Ausfuehren(AppDbContext db, ILogger log)
    {
        db.Database.ExecuteSqlRaw(@"
            CREATE TABLE IF NOT EXISTS ""KarteInhalte"" (
                ""Id"" INTEGER NOT NULL CONSTRAINT ""PK_KarteInhalte"" PRIMARY KEY AUTOINCREMENT,
                ""Hash"" TEXT NOT NULL,
                ""Vorderseite"" TEXT NOT NULL,
                ""Rueckseite"" TEXT NOT NULL,
                ""BildVorderseite"" TEXT NOT NULL,
                ""BildRueckseite"" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ""IX_KarteInhalte_Hash"" ON ""KarteInhalte"" (""Hash"");");

        DatenbankSchema.SpalteErgaenzen(db, "Karten", "InhaltId", "INTEGER NOT NULL DEFAULT 0");
        db.Database.ExecuteSqlRaw(@"CREATE INDEX IF NOT EXISTS ""IX_Karten_InhaltId"" ON ""Karten"" (""InhaltId"");");

        if (!DatenbankSchema.HatSpalte(db, "Karten", "Vorderseite"))
            return;

        // Sehr alte Datenbanken kennen die Bild-Spalten noch nicht.
        DatenbankSchema.SpalteErgaenzen(db, "Karten", "BildVorderseite", "TEXT NOT NULL DEFAULT ''");
        DatenbankSchema.SpalteErgaenzen(db, "Karten", "BildRueckseite", "TEXT NOT NULL DEFAULT ''");

        Sichern(db, log);

        var verbindung = db.Database.GetDbConnection();
        var warOffen = verbindung.State == System.Data.ConnectionState.Open;
        if (!warOffen) verbindung.Open();
        try
        {
            using var tx = verbindung.BeginTransaction();

            var zeilen = new List<(long Id, string V, string R, string BV, string BR)>();
            using (var lesen = verbindung.CreateCommand())
            {
                lesen.Transaction = tx;
                lesen.CommandText = "SELECT Id, Vorderseite, Rueckseite, BildVorderseite, BildRueckseite FROM Karten WHERE InhaltId = 0";
                using var r = lesen.ExecuteReader();
                while (r.Read())
                    zeilen.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));
            }

            var ids = new Dictionary<string, long>();
            using (var vorhanden = verbindung.CreateCommand())
            {
                vorhanden.Transaction = tx;
                vorhanden.CommandText = "SELECT Hash, Id FROM KarteInhalte";
                using var r = vorhanden.ExecuteReader();
                while (r.Read()) ids[r.GetString(0)] = r.GetInt64(1);
            }

            using var einfuegen = verbindung.CreateCommand();
            einfuegen.Transaction = tx;
            einfuegen.CommandText = "INSERT INTO KarteInhalte (Hash, Vorderseite, Rueckseite, BildVorderseite, BildRueckseite) VALUES ($h, $v, $r, $bv, $br); SELECT last_insert_rowid();";
            var pH = Parameter(einfuegen, "$h"); var pV = Parameter(einfuegen, "$v"); var pR = Parameter(einfuegen, "$r");
            var pBV = Parameter(einfuegen, "$bv"); var pBR = Parameter(einfuegen, "$br");

            using var zuordnen = verbindung.CreateCommand();
            zuordnen.Transaction = tx;
            zuordnen.CommandText = "UPDATE Karten SET InhaltId = $i WHERE Id = $k";
            var pI = Parameter(zuordnen, "$i"); var pK = Parameter(zuordnen, "$k");

            foreach (var z in zeilen)
            {
                var hash = KarteInhalt.HashBilden(z.V, z.R, z.BV, z.BR);
                if (!ids.TryGetValue(hash, out var inhaltId))
                {
                    pH.Value = hash; pV.Value = z.V; pR.Value = z.R; pBV.Value = z.BV; pBR.Value = z.BR;
                    inhaltId = Convert.ToInt64(einfuegen.ExecuteScalar());
                    ids[hash] = inhaltId;
                }
                pI.Value = inhaltId; pK.Value = z.Id;
                zuordnen.ExecuteNonQuery();
            }

            tx.Commit();
            log.LogInformation("Karten-Inhalte: {Karten} Karten auf {Inhalte} eindeutige Inhalte umgestellt.", zeilen.Count, ids.Count);
        }
        finally
        {
            if (!warOffen) verbindung.Close();
        }

        // Erst nach erfolgreicher Übernahme entfernen.
        db.Database.ExecuteSqlRaw("ALTER TABLE \"Karten\" DROP COLUMN \"Vorderseite\";");
        db.Database.ExecuteSqlRaw("ALTER TABLE \"Karten\" DROP COLUMN \"Rueckseite\";");
        db.Database.ExecuteSqlRaw("ALTER TABLE \"Karten\" DROP COLUMN \"BildVorderseite\";");
        db.Database.ExecuteSqlRaw("ALTER TABLE \"Karten\" DROP COLUMN \"BildRueckseite\";");
    }

    private static System.Data.Common.DbParameter Parameter(System.Data.Common.DbCommand befehl, string name)
    {
        var p = befehl.CreateParameter();
        p.ParameterName = name;
        befehl.Parameters.Add(p);
        return p;
    }

    private static void Sichern(AppDbContext db, ILogger log)
    {
        try
        {
            var pfad = db.Database.GetDbConnection().DataSource;
            if (!File.Exists(pfad)) return;
            db.Database.ExecuteSqlRaw("PRAGMA wal_checkpoint(FULL);");
            var ziel = pfad + ".vor-inhalte-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
            File.Copy(pfad, ziel, overwrite: false);
            log.LogInformation("Datenbank-Sicherung vor der Umstellung: {Ziel}", ziel);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Die Sicherung vor der Umstellung der Karten-Inhalte ist fehlgeschlagen; die Umstellung wurde nicht durchgeführt.", ex);
        }
    }
}
