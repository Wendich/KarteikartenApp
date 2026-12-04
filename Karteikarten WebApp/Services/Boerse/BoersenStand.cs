namespace Karteikarten_WebApp.Services.Boerse;

// Spielstand eines Nutzers im Börsenspiel. Wird als JSON in der Tabelle „BoersenDepots“ gespeichert.
// Die (englischen) Feldnamen entsprechen genau den Namen, die wwwroot/boerse/app.js erwartet.
// Zeiten sind Unix-Sekunden (double), Beträge in der Spielwährung (settings.currency).

public sealed class BoersenEinstellungen
{
    public string Currency { get; set; } = "EUR";
    public double FeeFixed { get; set; } = 1.0;
    public double FeePct { get; set; }
    public double FeeMin { get; set; }
    public bool Fractional { get; set; } = true;
    public bool AfterHours { get; set; }
    /// <summary>Name in Rangliste und Gruppen (leer = Benutzername).</summary>
    public string? PlayerName { get; set; }
    /// <summary>In der öffentlichen Rangliste erscheinen (freiwillig, Vorgabe aus).</summary>
    public bool Ranking { get; set; }
}

/// <summary>Sparplan: kauft regelmäßig für einen festen Betrag (inkl. Gebühr) ein Wertpapier.</summary>
public sealed class BoersenSparplan
{
    public string Id { get; set; } = "";
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public double Amount { get; set; }
    /// <summary>„monthly“ oder „weekly“.</summary>
    public string Interval { get; set; } = "monthly";
    /// <summary>Monatlich: Tag 1–28; wöchentlich: 1 = Montag … 5 = Freitag.</summary>
    public int Day { get; set; } = 1;
    public bool Active { get; set; } = true;
    public double Created { get; set; }
    public double Next { get; set; }
    public double? LastRun { get; set; }
    public string? LastNote { get; set; }
    public int Runs { get; set; }
}

/// <summary>Gutgeschriebene Dividende (am Ex-Tag, ohne Steuern).</summary>
public sealed class BoersenDividende
{
    public double Ts { get; set; }
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public double Qty { get; set; }
    public double PerShare { get; set; }
    public string? Currency { get; set; }
    public double Fx { get; set; } = 1;
    public double Amount { get; set; }
}

public sealed class BoersenEinzahlung
{
    public double Ts { get; set; }
    public double Amount { get; set; }
    public string Note { get; set; } = "";
}

public sealed class BoersenPosition
{
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Currency { get; set; }
    public double Qty { get; set; }
    public double Cost { get; set; }
    public double Opened { get; set; }
}

public sealed class BoersenAnhang
{
    public double? Sl { get; set; }
    public string SlMode { get; set; } = "price";
    public double? Tp { get; set; }
    public string TpMode { get; set; } = "price";
}

public sealed class BoersenOrder
{
    public string Id { get; set; } = "";
    public double Created { get; set; }
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Currency { get; set; }
    public string Side { get; set; } = "buy";
    public string Type { get; set; } = "market";
    public double Qty { get; set; }
    public double? Limit { get; set; }
    public double? Stop { get; set; }
    public double? TrailPct { get; set; }
    public double? TrailRef { get; set; }
    public double? ValidUntil { get; set; }
    public BoersenAnhang? Attach { get; set; }
    public string? Oco { get; set; }
    public string? Parent { get; set; }
    public string Status { get; set; } = "open";
    public double Reserved { get; set; }
    public double LastChecked { get; set; }
    public bool Triggered { get; set; }
    public double? TriggeredAt { get; set; }
    public string? Reason { get; set; }
    public double? FilledPrice { get; set; }
    public double? ClosedAt { get; set; }
    /// <summary>Von einem Sparplan erzeugt (Id des Plans).</summary>
    public string? Plan { get; set; }
}

public sealed class BoersenTransaktion
{
    public string Id { get; set; } = "";
    public double Ts { get; set; }
    public string OrderId { get; set; } = "";
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string Side { get; set; } = "";
    public string Type { get; set; } = "";
    public double Qty { get; set; }
    public double Price { get; set; }
    public string? Currency { get; set; }
    public double Fx { get; set; } = 1;
    public double Gross { get; set; }
    public double Fee { get; set; }
    public double Total { get; set; }
    public double? Realized { get; set; }
}

public sealed class BoersenStand
{
    public int Version { get; set; } = 1;
    public double Created { get; set; }
    public BoersenEinstellungen Settings { get; set; } = new();
    public double Cash { get; set; }
    public List<BoersenEinzahlung> Deposits { get; set; } = [];
    public Dictionary<string, BoersenPosition> Positions { get; set; } = [];
    public List<BoersenOrder> Orders { get; set; } = [];
    public List<BoersenTransaktion> Transactions { get; set; } = [];
    public List<string> Watchlist { get; set; } = [];
    /// <summary>Depotwert-Verlauf als [Zeit, Wert].</summary>
    public List<double[]> History { get; set; } = [];
    public List<BoersenSparplan> Plans { get; set; } = [];
    public List<BoersenDividende> Dividends { get; set; } = [];
    /// <summary>Je Symbol: bis zu welchem Ex-Tag Dividenden schon geprüft sind.</summary>
    public Dictionary<string, double> DivChecked { get; set; } = [];
}
