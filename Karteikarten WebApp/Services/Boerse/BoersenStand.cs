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

/// <summary>Ein Vorschlag des KI-Agenten, der auf die Bestätigung des Nutzers wartet (Betriebsart „ask“).</summary>
public sealed class BoersenAgentVorschlag
{
    public string Id { get; set; } = "";
    public double Ts { get; set; }
    /// <summary>Verfällt zu diesem Zeitpunkt, weil sich der Kurs weiterbewegt.</summary>
    public double Until { get; set; }
    /// <summary>„buy“ oder „sell“.</summary>
    public string Side { get; set; } = "buy";
    public double Qty { get; set; }
    /// <summary>Kurs in der Spielwährung, bei dem der Vorschlag entstand.</summary>
    public double Price { get; set; }
    /// <summary>Einsatz in der Spielwährung (nur beim Kauf, inkl. Gebühr).</summary>
    public double Amount { get; set; }
    public string Reason { get; set; } = "";
}

/// <summary>Eine Zeile im Tagebuch des KI-Agenten.</summary>
public sealed class BoersenAgentNotiz
{
    public double Ts { get; set; }
    /// <summary>„buy“, „sell“, „ask“, „skip“ oder „info“ – nur zum Einfärben.</summary>
    public string Kind { get; set; } = "info";
    public string Text { get; set; } = "";
}

/// <summary>
/// KI-Agent: kauft und verkauft ein Wertpapier selbsttätig nach Schwellen („Bemaßungen“), die der
/// Nutzer einstellt. Alles wird vom Bezugskurs aus gemessen, den der Nutzer beim Speichern einpegelt.
/// In der Betriebsart „ask“ handelt der Agent nicht selbst, sondern legt einen Vorschlag vor.
/// </summary>
public sealed class BoersenAgent
{
    public string Id { get; set; } = "";
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Currency { get; set; }
    /// <summary>Einsatz je Kaufstufe in der Spielwährung, Gebühr eingeschlossen.</summary>
    public double Amount { get; set; }
    /// <summary>Kaufen, sobald der Kurs um so viel Prozent unter den Bezugskurs fällt.</summary>
    public double BuyDropPct { get; set; } = 3;
    /// <summary>Verkaufen, sobald der Kurs um so viel Prozent ueber dem eigenen Einstand liegt.</summary>
    public double TakeProfitPct { get; set; } = 6;
    /// <summary>Verkaufen, sobald der Kurs um so viel Prozent unter den Einstand fällt. 0 = aus.</summary>
    public double StopLossPct { get; set; } = 10;
    /// <summary>Wie oft der Agent höchstens nachkauft, bevor er auf den Verkauf wartet (1–10).</summary>
    public int MaxSteps { get; set; } = 3;
    /// <summary>„auto“ = handelt selbst, „ask“ = schlägt nur vor.</summary>
    public string Mode { get; set; } = "ask";
    public bool Active { get; set; } = true;

    /// <summary>Eingepegelter Bezugskurs in der Spielwährung: Grundlage der ersten Kaufschwelle.</summary>
    public double RefPrice { get; set; }
    /// <summary>Wann zuletzt eingepegelt wurde.</summary>
    public double RefAt { get; set; }
    /// <summary>Kurs des letzten eigenen Kaufs – Grundlage der Schwelle fuer die nächste Stufe.</summary>
    public double? LastBuyPrice { get; set; }
    /// <summary>Stücke, die dieser Agent selbst hält (nie mehr verkaufen als das).</summary>
    public double HeldQty { get; set; }
    /// <summary>Was diese Stücke gekostet haben, Gebühr eingeschlossen.</summary>
    public double HeldCost { get; set; }
    /// <summary>Wie viele Kaufstufen in der laufenden Runde schon gezogen sind.</summary>
    public int Steps { get; set; }

    public double Created { get; set; }
    public double? LastRun { get; set; }
    public string? LastNote { get; set; }
    public int Buys { get; set; }
    public int Sells { get; set; }
    /// <summary>Summe aller abgeschlossenen Runden dieses Agenten in der Spielwährung.</summary>
    public double Realized { get; set; }
    public List<BoersenAgentVorschlag> Pending { get; set; } = [];
    /// <summary>
    /// Eigene Orders, die noch offen sind (Börse zu). Sobald eine ausgeführt ist, trägt
    /// <c>AgentNachtragen</c> sie in HeldQty/HeldCost nach – sonst würde der Agent sie nie bemerken.
    /// </summary>
    public List<string> OpenOrders { get; set; } = [];
    public List<BoersenAgentNotiz> Log { get; set; } = [];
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
    /// <summary>Von einem KI-Agenten erzeugt (Id des Agenten).</summary>
    public string? Agent { get; set; }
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
    public List<BoersenAgent> Agents { get; set; } = [];
    public List<BoersenDividende> Dividends { get; set; } = [];
    /// <summary>Je Symbol: bis zu welchem Ex-Tag Dividenden schon geprüft sind.</summary>
    public Dictionary<string, double> DivChecked { get; set; } = [];
}
