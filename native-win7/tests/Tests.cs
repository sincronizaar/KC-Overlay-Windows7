// Synthetic regression tests, not captured game logs. GPL-3.0 (2026-12-25).
using System;
using System.IO;
using System.Linq;
using KCNative;

internal static class Tests
{
    private static int count;
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("FAIL: " + label);
        Console.WriteLine("PASS: " + label); count++;
    }
    public static int Main()
    {
        try
        {
            var e = LogParser.Parse("[01:02:03] [Client thread/INFO]: [CHAT] remove, remover, list, lista, Alpha, BETA, alpha");
            Check(e.Kind == EventKind.Snapshot && e.Names.SequenceEqual(new[] { "Alpha", "BETA" }), "TAB list and case-insensitive deduplication");
            e = LogParser.Parse("[CHAT] remove, remover, list, lista, Solo");
            Check(e.Kind == EventKind.Snapshot && e.Names.SequenceEqual(new[] { "Solo" }), "Single player lobby list");
            e = LogParser.Parse("[CHAT] Jogadores (2): [VIP] Alpha, +Bravo");
            Check(e.Kind == EventKind.Snapshot && e.Names.SequenceEqual(new[] { "Alpha", "Bravo" }), "/jogando list");
            Check(LogParser.Parse("[CHAT] Jogadores (2)") == null, "Malformed room listing ignored");
            Check(LogParser.Parse("[CHAT] Player: hello, other") == null, "Ordinary chat excluded");
            Check(LogParser.Parse("[CHAT] §a[VIP] Alpha entrou na sala (2/16)!").Kind == EventKind.Join, "Joined with formatting");
            Check(LogParser.Parse("[CHAT] Alpha saiu da sala").Kind == EventKind.Leave, "Leave");
            Check(LogParser.Parse("[CHAT] Alpha morreu! KILL FINAL").Kind == EventKind.Leave, "Final kill");
            Check(LogParser.Parse("[CHAT] Enviando para bw01").Kind == EventKind.Clear, "Room transition");
            Check(!LogParser.ValidNick("bad/nick") && LogParser.ValidNick("valid_123"), "Input validity");

            string json = "{\"success\":true,\"response\":{\"stats\":{\"bedwars\":{\"level\":54,\"wins\":20,\"losses\":5,\"final_kills\":10,\"final_deaths\":2},\"duels\":{\"bridge_level\":2,\"bridge_wins\":4,\"bridge_losses\":1}}}}";
            ApiResult a = ApiJson.Parse(json);
            Check(a.Profile.Modes[0].Level == 54 && Stats.Ratio(a.Profile.Modes[0].Wins, a.Profile.Modes[0].Losses) == 4.0, "BedWars and W/L");
            Check(Stats.Ratio(a.Profile.Modes[0].FinalKills, a.Profile.Modes[0].FinalDeaths) == 5.0, "FKDR");
            Check(a.Profile.Modes[7].Level == 2 && a.Profile.Modes[7].Wins == 4, "The Bridge separate data");
            Check(a.Profile.Modes[0].Winstreak == null && a.Profile.Modes[8].Any == false, "Missing stats stay unknown");
            Check(Stats.Ratio(2,0) == null, "Zero denominator handled");
            Check(ApiJson.Parse("{\"success\":false}").Profile == null, "Unavailable profile not called a nick");
            Check(ApiJson.Parse("{}").Status == "Resposta inválida", "Missing success flag safe");
            Check(ApiJson.Parse("{\"success\":true,\"response\":{}}").Profile.Modes.All(m => !m.Any), "Missing stats object safe");

            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".log");
            try
            {
                File.WriteAllText(path, "[CHAT] Old entrou na sala\n");
                var tail = new LogTail();
                Check(tail.Poll(path).Single().Kind == EventKind.Source, "Startup does not replay old room");
                File.AppendAllText(path, "[CHAT] Alpha entrou");
                Check(tail.Poll(path).Count == 0, "Incomplete log line retained");
                File.AppendAllText(path, " na sala\n[CHAT] Bravo saiu da sala\n");
                var batch = tail.Poll(path);
                Check(batch.Count == 2 && batch[0].Names[0] == "Alpha" && batch[1].Kind == EventKind.Leave, "Incremental log parsing");
                Check(tail.Poll(path).Count == 0, "No duplicated log lines");
                File.WriteAllText(path, "[CHAT] list, New\n");
                batch = tail.Poll(path);
                Check(batch.Count == 2 && batch[0].Kind == EventKind.Clear && batch[1].Kind == EventKind.Snapshot, "Truncated log resets state");
            }
            finally { File.Delete(path); }
            Console.WriteLine(count + " checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
