namespace Karteikarten_WebApp.Services;

/// <summary>
/// Haelt die Nachrichtenfeeds warm, die wirklich jemand liest.
///
/// Das Gegenstueck zur naheliegenden Loesung „alle Feeds alle fuenf Minuten abholen“:
/// die Seite kennt rund vierzig Quellen, und die meisten sieht an einem Tag niemand an.
/// Sie alle im Takt abzufragen hiesse, die Anbieter staerker zu belasten als heute, wo
/// nur geholt wird, was jemand aufschlaegt. Darum holt dieser Dienst nur die Feeds nach,
/// die in den letzten zwei Stunden jemand gelesen hat - und die dann im Fuenfminutentakt.
///
/// Zwei weitere Punkte machen das billig, sie stecken in <see cref="NachrichtenFeeds"/>:
/// der Abruf ist ein Bedingungsabruf (der Anbieter antwortet meist nur „304 unveraendert“
/// und schickt gar keinen Inhalt), und es fragt immer nur einer, egal wie viele Besucher
/// gleichzeitig dieselbe Zeitung oeffnen.
///
/// Der Takt von acht Sekunden verteilt die Abrufe: nie gehen mehrere Anfragen gleichzeitig
/// hinaus, und mehr als siebeneinhalb in der Minute koennen es gar nicht werden. Dass die
/// Seite schneller aufgeht, ist der angenehme Nebeneffekt - was warm ist, steht schon da.
/// </summary>
public sealed class NachrichtenWaermer : BackgroundService
{
    private static readonly TimeSpan Anlauf = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Takt = TimeSpan.FromSeconds(8);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Beim Start hat der Rechner Wichtigeres zu tun, und warm ist ohnehin noch nichts.
        try { await Task.Delay(Anlauf, ct); } catch (OperationCanceledException) { return; }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await NachrichtenFeeds.EinenWarmhaltenAsync(ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                // Ein hakender Anbieter darf den Dienst nicht beenden; die Pause steht
                // im Eintrag des Feeds, der naechste Durchgang nimmt einen anderen.
            }

            try { await Task.Delay(Takt, ct); } catch (OperationCanceledException) { return; }
        }
    }
}
