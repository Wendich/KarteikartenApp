using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Data;

/// <summary>Verbindet die App mit der SQLite-Datenbank.</summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Stapel> Stapel { get; set; } = default!;
    public DbSet<StapelBericht> StapelBerichte { get; set; } = default!;
    public DbSet<Karte> Karten { get; set; } = default!;
    public DbSet<KarteInhalt> KarteInhalte { get; set; } = default!;
    public DbSet<Gruppe> Gruppen { get; set; } = default!;
    public DbSet<Notiz> Notizen { get; set; } = default!;
    public DbSet<Benutzer> Benutzer { get; set; } = default!;
    public DbSet<ChatOrdner> ChatOrdner { get; set; } = default!;
    public DbSet<ChatVorlage> ChatVorlagen { get; set; } = default!;
    public DbSet<Chat> Chats { get; set; } = default!;
    public DbSet<ChatNachricht> ChatNachrichten { get; set; } = default!;
    public DbSet<ApiEinstellungen> ApiEinstellungen { get; set; } = default!;
    public DbSet<ApiProfil> ApiProfile { get; set; } = default!;

    public DbSet<NotizOrdner> NotizOrdner { get; set; } = default!;
    public DbSet<NotizVersion> NotizVersionen { get; set; } = default!;

    /// <summary>Anzahl gelernter Karten je Benutzer und Tag (Lernserie).</summary>
    public DbSet<Lernprotokoll> Lernprotokolle { get; set; } = default!;

    /// <summary>Vom AI-Chat erzeugte Dateien (CSV, TXT).</summary>
    public DbSet<ChatDatei> ChatDateien { get; set; } = default!;

    /// <summary>Alter Community-Chat – bleibt als Archiv erhalten (nur lesend).</summary>
    public DbSet<CommunityNachricht> CommunityNachrichten { get; set; } = default!;

    public DbSet<CommunityKanal> CommunityKanaele { get; set; } = default!;
    public DbSet<CommunityReaktion> CommunityReaktionen { get; set; } = default!;
    public DbSet<CommunityErwaehnung> CommunityErwaehnungen { get; set; } = default!;
    public DbSet<CommunityBlockierung> CommunityBlockierungen { get; set; } = default!;
    public DbSet<CommunityBericht> CommunityBerichte { get; set; } = default!;

    /// <summary>Community-Nachrichtenportal.</summary>
    public DbSet<Artikel> Artikel { get; set; } = default!;
    public DbSet<ArtikelKommentar> ArtikelKommentare { get; set; } = default!;
    public DbSet<ArtikelReaktion> ArtikelReaktionen { get; set; } = default!;
    public DbSet<DemoSpeicherung> DemoSpeicherungen { get; set; } = default!;
    public DbSet<PcBrueckeSchluessel> PcBrueckeSchluessel { get; set; } = default!;

    /// <summary>Zugangstoken der openDAW-Sicherung, einer je Konto.</summary>
    public DbSet<DawWolkeSchluessel> DawWolkeSchluessel { get; set; } = default!;

    /// <summary>Börsenspiel: ein Spielstand je Nutzer.</summary>
    public DbSet<BoersenDepot> BoersenDepots { get; set; } = default!;

    /// <summary>Börsenspiel: ein Firmentext je Wertpapier, geteilt von allen Spielern.</summary>
    public DbSet<BoersenFirmaSatz> BoersenFirmen { get; set; } = default!;

    /// <summary>Bedeutungs-Vektoren für die semantische Suche (eine Zeile je Karte/Notiz).</summary>
    public DbSet<Einbettung> Einbettungen { get; set; } = default!;

    /// <summary>Mitschrift: wer wann welches Sprachmodell benutzt hat (ohne Gesprächsinhalte).</summary>
    public DbSet<Modellnutzung> Modellnutzungen { get; set; } = default!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Gruppe>().HasIndex(g => new { g.UserId, g.Name }).IsUnique();
        modelBuilder.Entity<Stapel>().HasIndex(s => s.GruppeId);
        modelBuilder.Entity<Stapel>()
            .HasOne(s => s.Gruppe).WithMany(g => g.Stapel).HasForeignKey(s => s.GruppeId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Notiz>().HasIndex(n => n.GruppeId);
        modelBuilder.Entity<Notiz>().HasIndex(n => n.GastBesitzHash);
        modelBuilder.Entity<Notiz>()
            .HasOne(n => n.Gruppe).WithMany(g => g.Notizen).HasForeignKey(n => n.GruppeId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<KarteInhalt>().HasIndex(i => i.Hash).IsUnique();
        modelBuilder.Entity<Karte>().HasIndex(k => k.InhaltId);
        modelBuilder.Entity<Karte>()
            .HasOne(k => k.Inhalt).WithMany().HasForeignKey(k => k.InhaltId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Karte>().Navigation(k => k.Inhalt).AutoInclude();
        modelBuilder.Entity<Karte>().Ignore(k => k.Vorderseite).Ignore(k => k.Rueckseite)
            .Ignore(k => k.BildVorderseite).Ignore(k => k.BildRueckseite);

        // Je Nutzer, Artikel und Reaktionstyp nur ein Eintrag (kein doppeltes "Gefällt mir").
        modelBuilder.Entity<ArtikelReaktion>()
            .HasIndex(r => new { r.ArtikelId, r.UserId, r.Typ })
            .IsUnique();

        // Mitschrift der Modellnutzung: Die Auswertung fragt immer nach Zeitpunkt,
        // meist zusätzlich eingegrenzt auf ein Konto.
        modelBuilder.Entity<Modellnutzung>().HasIndex(m => m.Zeitpunkt);
        modelBuilder.Entity<Modellnutzung>().HasIndex(m => new { m.Benutzer, m.Zeitpunkt });

        modelBuilder.Entity<CommunityKanal>().HasIndex(k => k.Slug).IsUnique();
        modelBuilder.Entity<CommunityNachricht>().HasIndex(n => new { n.KanalId, n.Id });
        modelBuilder.Entity<CommunityReaktion>().HasIndex(r => new { r.NachrichtId, r.UserId, r.Emoji }).IsUnique();
        modelBuilder.Entity<CommunityErwaehnung>().HasIndex(e => new { e.ErwaehntUserId, e.Gelesen });
        modelBuilder.Entity<CommunityBlockierung>().HasIndex(b => new { b.BlockiererId, b.BlockierterId }).IsUnique();
        modelBuilder.Entity<CommunityBericht>().HasIndex(b => new { b.NachrichtId, b.MelderId }).IsUnique();

        modelBuilder.Entity<Lernprotokoll>()
            .HasIndex(l => new { l.UserId, l.Datum })
            .IsUnique();

        modelBuilder.Entity<NotizVersion>()
            .HasIndex(v => new { v.NotizId, v.Erstellt });

        modelBuilder.Entity<ArtikelKommentar>()
            .HasIndex(k => k.ArtikelId);

        modelBuilder.Entity<Artikel>()
            .HasIndex(a => new { a.Veroeffentlicht, a.VeroeffentlichtAm });

        modelBuilder.Entity<DemoSpeicherung>()
            .HasKey(d => d.TokenHash);
        modelBuilder.Entity<DemoSpeicherung>()
            .HasIndex(d => d.Ablauf);

        modelBuilder.Entity<PcBrueckeSchluessel>()
            .HasKey(p => p.BenutzerId);
        modelBuilder.Entity<BoersenDepot>()
            .HasKey(b => b.UserId);
        modelBuilder.Entity<BoersenFirmaSatz>()
            .HasKey(b => b.Symbol);
        modelBuilder.Entity<PcBrueckeSchluessel>()
            .HasIndex(p => p.Hash).IsUnique();
        modelBuilder.Entity<DawWolkeSchluessel>()
            .HasKey(d => d.BenutzerId);
        modelBuilder.Entity<DawWolkeSchluessel>()
            .HasIndex(d => d.Hash).IsUnique();

        // Je Inhalt genau eine Zeile; gesucht wird immer nach Besitzer und Art.
        modelBuilder.Entity<Einbettung>()
            .HasIndex(e => new { e.Art, e.FremdId }).IsUnique();
        modelBuilder.Entity<Einbettung>()
            .HasIndex(e => new { e.UserId, e.Art });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        InhalteAufloesen(AlleBekanntenHashes(Offene()));
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var offene = Offene();
        if (offene.Count > 0)
        {
            var hashes = offene.Select(k => HashVon(k)).Distinct().ToList();
            var vorhandene = await KarteInhalte.Where(i => hashes.Contains(i.Hash)).ToListAsync(cancellationToken);
            InhalteAufloesen(vorhandene.ToDictionary(i => i.Hash), offene);
        }
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private List<Karte> Offene() => ChangeTracker.Entries<Karte>()
        .Where(e => e.State != EntityState.Deleted && e.State != EntityState.Detached)
        // Karten mit bereits gesetztem InhaltId (Kopie eines Stapels) behalten ihren gemeinsamen Inhalt.
        .Where(e => e.Entity.InhaltGeaendert || (e.State == EntityState.Added && e.Entity.InhaltId == 0 && e.Entity.Inhalt == null))
        .Select(e => e.Entity).ToList();

    private static string HashVon(Karte k)
    {
        var (v, r, bv, br) = k.InhaltWerte();
        return KarteInhalt.HashBilden(v, r, bv, br);
    }

    private Dictionary<string, KarteInhalt> AlleBekanntenHashes(List<Karte> offene)
    {
        if (offene.Count == 0) return new();
        var hashes = offene.Select(HashVon).Distinct().ToList();
        return KarteInhalte.Where(i => hashes.Contains(i.Hash)).ToList().ToDictionary(i => i.Hash);
    }

    private void InhalteAufloesen(Dictionary<string, KarteInhalt> bekannt, List<Karte>? offene = null)
    {
        offene ??= Offene();
        foreach (var karte in offene)
        {
            var hash = HashVon(karte);
            if (karte.Inhalt?.Hash == hash) { karte.InhaltUebernommen(); continue; }
            if (!bekannt.TryGetValue(hash, out var inhalt))
            {
                var (v, r, bv, br) = karte.InhaltWerte();
                inhalt = new KarteInhalt { Hash = hash, Vorderseite = v, Rueckseite = r, BildVorderseite = bv, BildRueckseite = br };
                KarteInhalte.Add(inhalt);
                bekannt[hash] = inhalt;
            }
            karte.Inhalt = inhalt;
            karte.InhaltUebernommen();
        }
    }
}
