namespace Karteikarten_WebApp.Models;

public sealed class DemoSpeicherung
{
    public string TokenHash { get; set; } = "";
    public string KartenJson { get; set; } = "[]";
    public DateTime Geaendert { get; set; }
    public DateTime Ablauf { get; set; }
}
