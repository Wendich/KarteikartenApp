namespace Karteikarten_WebApp.Spiele.OpenTtd;

public sealed class OpenTtdOptionen
{
    public const string Abschnitt = "OpenTtd";
    // Relative paths are resolved against ContentRootPath, never the caller's working directory.
    public string InstalledNativeBinary { get; set; } = "App_Data/openttd/server/openttd";
}

public sealed record OpenTtdRaumDto(string Code, string Name, int Verbindungen, DateTimeOffset ErstelltAm);
public sealed record OpenTtdRaeumeDto(bool Verfuegbar, string? Hinweis, int MaxRaeume,
    IReadOnlyList<OpenTtdRaumDto> Raeume);

public sealed class OpenTtdFehler(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
