using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Eigene Rechenthreads für das Tiefentraining, fest auf der zweiten CPU des Servers. Die Website samt
/// Kauftraining läuft auf der ersten (start-server.sh), beides kann also gleichzeitig rechnen.
///
/// <para>Auf der zweiten CPU lebt auch das Sprachmodell (CPUs 48–95, 24 Threads). Deshalb nimmt das
/// Training nur die Hälfte ihrer Kerne, 72–95 samt Zwillingen 168–191, und das mit niedrigem Vorrang:
/// Für die 24 Modellthreads bleiben 24 ganze Kerne frei. Andere Kerne: Umgebungsvariable
/// BLUEPRINTHUB_TIEF_CPUS. Gibt es die CPUs auf einem Rechner nicht, laufen die Threads ungebunden.</para>
/// </summary>
internal sealed class BoersenTiefKerne : TaskScheduler
{
    private static readonly Lazy<BoersenTiefKerne> Einzige = new(() => new());
    public static BoersenTiefKerne Planer => Einzige.Value;

    private readonly BlockingCollection<Task> _aufgaben = [];
    [ThreadStatic] private static bool _eigener;
    /// <summary>Auf wie vielen CPUs die Threads wirklich festsitzen; 0 = ungebunden.</summary>
    public int Gebunden { get; }
    public int Faeden { get; }
    public override int MaximumConcurrencyLevel => Faeden;

    private BoersenTiefKerne()
    {
        var cpus = Lesen(Environment.GetEnvironmentVariable("BLUEPRINTHUB_TIEF_CPUS") ?? "72-95,168-191");
        var maske = new ulong[16];
        foreach (var c in cpus) maske[c / 64] |= 1UL << (c % 64);
        // Erst an einem Wegwerf-Thread ausprobieren, ob der Rechner diese CPUs hat
        var geht = false;
        var probe = new Thread(() => geht = cpus.Length > 0 && Binden(maske));
        probe.Start(); probe.Join();
        Gebunden = geht ? cpus.Length : 0;
        Faeden = geht ? cpus.Length : Math.Clamp(Environment.ProcessorCount / 4, 1, 48);
        for (var i = 0; i < Faeden; i++)
            new Thread(() =>
            {
                if (geht) Binden(maske);
                _eigener = true;
                foreach (var t in _aufgaben.GetConsumingEnumerable()) TryExecuteTask(t);
            }) { IsBackground = true, Name = "Tiefentraining" }.Start();
    }

    private static bool Binden(ulong[] maske)
    {
        if (!OperatingSystem.IsLinux()) return false;
        try
        {
            if (sched_setaffinity(0, maske.Length * 8, maske) != 0) return false;
            _ = setpriority(0, 0, 10);              // gilt unter Linux nur für diesen Thread
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    /// <summary>„72-95,168-191“ → die einzelnen Nummern; Unlesbares wird übergangen.</summary>
    internal static int[] Lesen(string text) => [.. text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .SelectMany(t =>
        {
            var x = t.Split('-');
            return int.TryParse(x[0], out var a) && int.TryParse(x[^1], out var b) && a >= 0 && b >= a && b < 1024
                ? Enumerable.Range(a, b - a + 1) : [];
        }).Distinct()];

    protected override void QueueTask(Task task) => _aufgaben.Add(task);
    protected override bool TryExecuteTaskInline(Task task, bool warSchonDran) => _eigener && TryExecuteTask(task);
    protected override IEnumerable<Task> GetScheduledTasks() => _aufgaben.ToArray();

    [DllImport("libc", SetLastError = true)] private static extern int sched_setaffinity(int pid, nint groesse, ulong[] maske);
    [DllImport("libc", SetLastError = true)] private static extern int setpriority(int art, uint wer, int wert);
}
