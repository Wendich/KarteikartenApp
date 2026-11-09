// ### AUSBAUSTAND 2026-10-24-A ###
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Data;

/// <summary>
/// Kleine Helfer für die beim Start durchgeführte Schema-Angleichung.
///
/// Hintergrund: Die App legt die Datenbank mit <c>EnsureCreated()</c> an. Dabei
/// werden Spalten, die später zum Modell hinzugekommen sind, in einer bereits
/// bestehenden Datenbank <b>nicht</b> ergänzt. Deshalb werden fehlende Spalten
/// hier beim Start nachgezogen – ohne vorhandene Daten zu verlieren.
///
/// Die Prüfung läuft bewusst über eine direkte ADO.NET-Abfrage statt über
/// <c>SqlQueryRaw&lt;int&gt;</c>: Letzteres umschließt die Abfrage und erwartet
/// eine Spalte namens „Value“, was je nach EF-Core-Version zu Fehlern führt.
/// </summary>
public static class DatenbankSchema
{
    /// <summary>Prüft, ob eine Tabelle eine bestimmte Spalte besitzt.</summary>
    public static bool HatSpalte(AppDbContext db, string tabelle, string spalte)
    {
        var verbindung = db.Database.GetDbConnection();
        var warOffen = verbindung.State == System.Data.ConnectionState.Open;
        if (!warOffen)
            verbindung.Open();

        try
        {
            using var befehl = verbindung.CreateCommand();
            // pragma_table_info verträgt keine Parameter für den Tabellennamen in
            // allen SQLite-Versionen – der Name kommt ausschließlich aus dem Code,
            // nicht aus Benutzereingaben, und wird zusätzlich maskiert.
            befehl.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{Maskieren(tabelle)}') WHERE name = '{Maskieren(spalte)}';";
            var ergebnis = befehl.ExecuteScalar();
            return Convert.ToInt32(ergebnis) > 0;
        }
        finally
        {
            if (!warOffen)
                verbindung.Close();
        }
    }

    /// <summary>
    /// Ergänzt eine Spalte, falls sie noch fehlt. Liefert true, wenn sie
    /// tatsächlich hinzugefügt wurde. Ein bereits vorhandener Spaltenname wird
    /// still übergangen, damit mehrfaches Ausführen unschädlich bleibt.
    /// </summary>
    /// <param name="definition">SQL-Teil nach dem Spaltennamen, z. B. <c>TEXT NOT NULL DEFAULT ''</c>.</param>
    public static bool SpalteErgaenzen(AppDbContext db, string tabelle, string spalte, string definition)
    {
        if (HatSpalte(db, tabelle, spalte))
            return false;

        try
        {
            // Bezeichner lassen sich nicht parametrisieren; sie stammen nur aus festem Code und werden maskiert.
            var sql = "ALTER TABLE \"" + Maskieren(tabelle) + "\" ADD COLUMN \"" + Maskieren(spalte) + "\" " + definition + ";";
            db.Database.ExecuteSqlRaw(sql);
            return true;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 && ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase))
        {
            // Spalte war doch schon da (z. B. paralleler Start) – kein Fehlerfall.
            return false;
        }
    }

    /// <summary>Einfache Maskierung einfacher Anführungszeichen für Bezeichner.</summary>
    private static string Maskieren(string bezeichner) => bezeichner.Replace("'", "''").Replace("\"", "");
}
