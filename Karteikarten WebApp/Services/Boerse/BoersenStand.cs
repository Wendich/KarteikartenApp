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
}
