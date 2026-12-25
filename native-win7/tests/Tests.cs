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
            Check(ApiJson.Parse("{\"success\":false}").ProfileUnavailable && ApiJson.Parse("{\"success\":false}").Profile == null, "Unavailable profile is a possible nick signal, not proof");
            Check(ApiJson.Parse("{}").Status == "Resposta inválida", "Missing success flag safe");
            Check(ApiJson.Parse("{\"success\":true,\"response\":{}}").Profile.Modes.All(m => !m.Any), "Missing stats object safe");

            var colored = ApiJson.Parse("{\"success\":true,\"response\":{\"rank_tag\":{\"color\":\"#55ff55\"},\"clan\":{\"tag\":\"ABC\",\"tag_color\":\"#ffaa00\"},\"stats\":{\"bedwars\":{\"level_badge\":{\"format\":\"§a1\",\"symbol\":\"*\"}}}}}");
            Check(colored.Profile.RankColor == "#55ff55" && colored.Profile.Clan == "ABC" &&
                colored.Profile.Modes[0].LevelFormat == "§a1", "Rank, clan and level color metadata");
            Check(!ApiJson.Parse("{}").ProfileUnavailable, "Malformed response never marks possible nick");
            var budget = new RequestBudget();
            DateTime t = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
            Check(budget.TryStart(t, 0), "First request");
            Check(!budget.TryStart(t.AddMilliseconds(100), 1), "No rapid repeat");
            Check(!budget.TryStart(t.AddMilliseconds(250), 4), "Four concurrent maximum");
            for (int i = 1; i < RequestBudget.MaxPerMinute; i++)
                Check(budget.TryStart(t.AddMilliseconds(250*i), 0), "Burst request " + (i+1));
            Check(!budget.TryStart(t.AddSeconds(15), 0), "Rolling minute limit");
            Check(budget.TryStart(t.AddSeconds(60), 0), "Expired local rate slot releases");
            var headerBudget = new RequestBudget();
            headerBudget.Observe(new ApiResult("OK") { Remaining = 2 }, t, 1);
            Check(headerBudget.TryStart(t, 0), "Server balance permits a request");
            Check(!headerBudget.TryStart(t.AddSeconds(1), 0), "Server balance exhausted");
            var limited = new RequestBudget();
            limited.Observe(new ApiResult("Limite") { RateLimited = true, Wait = TimeSpan.FromSeconds(20) }, t, 0);
            Check(!limited.TryStart(t.AddSeconds(19), 0) && limited.TryStart(t.AddSeconds(20), 0), "Honor 429 retry delay");
            var outOfOrder = new RequestBudget();
            outOfOrder.Observe(new ApiResult("OK") { Remaining = 1 }, t, 0);
            outOfOrder.Observe(new ApiResult("OK") { Remaining = 9 }, t.AddSeconds(1), 0);
            Check(outOfOrder.ServerRemaining(t.AddSeconds(1)) == 1, "Out-of-order headers cannot restore quota");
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
