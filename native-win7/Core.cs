// KC Overlay Native Win7, experimental rewrite by sincronizar, 2026-12-25. Alpha 2: request budget and profile metadata.
// API fields and log formats adapted from KC Overlay by jafkc2 (GPL-3.0).
// Distributed under GNU GPL-3.0. See LICENSE and NOTICE.md.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace KCNative
{
    internal enum EventKind { Snapshot, Join, Leave, Clear, Source }
    internal sealed class LogEvent
    {
        public EventKind Kind;
        public string[] Names;
        public string Detail;
        public LogEvent(EventKind kind, string[] names = null, string detail = null)
        { Kind = kind; Names = names ?? new string[0]; Detail = detail ?? ""; }
    }

    internal static class LogParser
    {
        private static readonly Regex Nick = new Regex(@"^[A-Za-z0-9_]{1,16}$", RegexOptions.Compiled);
        private static readonly Regex Color = new Regex(@"§[0-9a-fk-or]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex JoinLeave = new Regex(@"^(?:\[[^\]]+\]\s*)*(?<name>[A-Za-z0-9_]{1,16})\s+(?<action>entrou na sala|saiu da sala)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Final = new Regex(@"^(?:\[[^\]]+\]\s*)*(?<name>[A-Za-z0-9_]{1,16})\s+morreu\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Players = new Regex(@"^Jogadores\s*\(\d+\)\s*:\s*(?<list>.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly HashSet<string> Reserved = new HashSet<string>(new[] { "remove", "remover", "list", "lista" }, StringComparer.OrdinalIgnoreCase);
        public static bool ValidNick(string s) { return !String.IsNullOrEmpty(s) && Nick.IsMatch(s); }
        private static string[] ParseNames(string value, bool explicitList)
        {
            var result = new List<string>();
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tokens = value.Split(',');
            if (tokens.Length > 256) return null;
            bool hasMarker = false;
            foreach (string raw in tokens)
            {
                string name = raw.Trim().TrimStart('+').Trim();
                name = Regex.Replace(name, @"^(?:\[[^\]]+\]\s*)+", "").Trim();
                if (name.Length == 0) continue;
                if (!explicitList && Reserved.Contains(name)) { hasMarker = true; continue; }
                if (!ValidNick(name)) return null;
                if (unique.Add(name)) result.Add(name);
            }
            if (explicitList || hasMarker || result.Count >= 2) return result.ToArray();
            return null;
        }
        public static LogEvent Parse(string line)
        {
            if (String.IsNullOrEmpty(line)) return null;
            int idx = line.IndexOf("[CHAT]", StringComparison.Ordinal);
            if (idx < 0)
            {
                if (line.IndexOf("Connecting to ", StringComparison.OrdinalIgnoreCase) >= 0)
                    return new LogEvent(EventKind.Clear, detail: "Conexão");
                return null;
            }
            string chat = Color.Replace(line.Substring(idx + 6), "").Trim();
            if (chat.StartsWith("Enviando para", StringComparison.OrdinalIgnoreCase))
                return new LogEvent(EventKind.Clear, detail: "Troca de sala");
            Match players = Players.Match(chat);
            if (players.Success)
            {
                var names = ParseNames(players.Groups["list"].Value, true);
                return names == null ? null : new LogEvent(EventKind.Snapshot, names, "/jogando");
            }
            Match m = JoinLeave.Match(chat);
            if (m.Success)
                return new LogEvent(m.Groups["action"].Value.StartsWith("entrou", StringComparison.OrdinalIgnoreCase) ? EventKind.Join : EventKind.Leave, new[] { m.Groups["name"].Value });
            if (chat.IndexOf("KILL FINAL", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                m = Final.Match(chat);
                if (m.Success) return new LogEvent(EventKind.Leave, new[] { m.Groups["name"].Value });
            }
            if (chat.IndexOf(',') >= 0)
            {
                var names = ParseNames(chat, false);
                if (names != null) return new LogEvent(EventKind.Snapshot, names, "Lista do TAB");
            }
            return null;
        }
    }

    // Only one log at a time. Never wait for the Mush API in the reader.
    internal sealed class LogTail
    {
        private string path = "";
        private long position;
        private DateTime created;
        private readonly List<byte> partial = new List<byte>();
        private bool discardLine;
        public List<LogEvent> Poll(string selected)
        {
            var output = new List<LogEvent>();
            if (String.IsNullOrEmpty(selected) || !File.Exists(selected))
            {
                if (path.Length != 0) { path = ""; partial.Clear(); output.Add(new LogEvent(EventKind.Source, detail: "")); }
                return output;
            }
            var info = new FileInfo(selected);
            using (var stream = new FileStream(selected, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (!String.Equals(path, selected, StringComparison.OrdinalIgnoreCase))
                {
                    path = selected;
                    created = info.CreationTimeUtc;
                    position = stream.Length; // do not revive stale room on initial attachment
                    partial.Clear(); discardLine = false;
                    output.Add(new LogEvent(EventKind.Source, detail: selected));
                    return output;
                }
                if (created != info.CreationTimeUtc || stream.Length < position)
                {
                    position = 0; created = info.CreationTimeUtc;
                    partial.Clear(); discardLine = false;
                    output.Add(new LogEvent(EventKind.Clear, detail: "Log reiniciado"));
                }
                stream.Position = position;
                byte[] buffer = new byte[8192];
                int budget = 65536;
                while (budget > 0)
                {
                    int count = stream.Read(buffer, 0, Math.Min(budget, buffer.Length));
                    if (count == 0) break;
                    budget -= count;
                    for (int i = 0; i < count; i++)
                    {
                        if (buffer[i] == 10)
                        {
                            if (!discardLine)
                            {
                                string line = Encoding.UTF8.GetString(partial.ToArray()).TrimEnd('\r');
                                LogEvent ev = LogParser.Parse(line);
                                if (ev != null) output.Add(ev);
                            }
                            partial.Clear(); discardLine = false;
                        }
                        else if (!discardLine)
                        {
                            if (partial.Count < 16384) partial.Add(buffer[i]);
                            else { partial.Clear(); discardLine = true; }
                        }
                    }
                    position = stream.Position;
                }
            }
            return output;
        }
    }

    internal static class LogPaths
    {
        public static IEnumerable<string> Known()
        {
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return new[] {
                Path.Combine(roaming, @".minecraft\logs\latest.log"),
                Path.Combine(local, @"Programs\cmlauncher\logs\latest.log"),
                Path.Combine(roaming, @".minecraft\logs\blclient\minecraft\latest.log"),
                Path.Combine(roaming, @".tlauncher\legacy\Minecraft\game\logs\latest.log"),
                Path.Combine(home, @".lunarclient\profiles\1.8\logs\latest.log"),
                Path.Combine(home, @".lunarclient\offline\multiver\logs\latest.log"),
                Path.Combine(roaming, @"silentclient\logs\main.log"),
                Path.Combine(roaming, @"CheatBreaker\downloads\logs\1.8.9\latest.log"),
                Path.Combine(roaming, @".Salwyrr\logs\latest.log"),
                Path.Combine(home, @".cubewhy\lunarcn\game\logs\latest.log")
            };
        }
        public static string Latest()
        {
            return Known().Where(File.Exists).Select(p => new FileInfo(p))
                .OrderByDescending(p => p.LastWriteTimeUtc).Select(p => p.FullName).FirstOrDefault() ?? "";
        }
    }

    internal sealed class Mode
    {
        public string Title, Group, Prefix, LevelKey;
        public bool Bedwars;
        public Mode(string title, string group, string prefix, string levelKey, bool bedwars = false)
        { Title = title; Group = group; Prefix = prefix; LevelKey = levelKey; Bedwars = bedwars; }
        public override string ToString() { return Title; }
        public static readonly Mode[] All = {
            new Mode("BedWars · Geral", "bedwars", "", "level", true),
            new Mode("BedWars · Solo", "bedwars", "solo_", "level", true),
            new Mode("BedWars · Duplas", "bedwars", "doubles_", "level", true),
            new Mode("BedWars · Trios", "bedwars", "3v3v3v3_", "level", true),
            new Mode("BedWars · Quartetos", "bedwars", "4v4v4v4_", "level", true),
            new Mode("BedWars · 1v1", "bedwars", "1v1_", "level", true),
            new Mode("BedWars · 2v2", "bedwars", "2v2_", "level", true),
            new Mode("The Bridge", "duels", "bridge_", "bridge_level"),
            new Mode("Fireball Fight", "duels", "fireball_fight_", "fireball_fight_level"),
            new Mode("Bed Fight", "duels", "bed_fight_", "bed_fight_level"),
            new Mode("UHC", "duels", "uhc_", "uhc_level"),
            new Mode("SkyWars", "skywars_r1", "", "level")
        };
    }
    internal sealed class Stats
    {
        public long? Level, Winstreak, Wins, Losses, Kills, Deaths, FinalKills, FinalDeaths;
        public string LevelFormat = "";
        public static double? Ratio(long? a, long? b)
        { return a.HasValue && b.HasValue && b.Value > 0 ? (double?)Math.Round((double)a.Value / b.Value, 2) : null; }
        public bool Any { get { return Level.HasValue || Winstreak.HasValue || Wins.HasValue || Losses.HasValue || Kills.HasValue || Deaths.HasValue || FinalKills.HasValue || FinalDeaths.HasValue; } }
    }
    internal sealed class Profile
    {
        public string Clan = "", RankColor = "", ClanColor = "";
        public Stats[] Modes = new Stats[Mode.All.Length];
    }
    internal sealed class ApiResult
    {
        public Profile Profile;
        public string Status;
        public TimeSpan Wait;
        public bool RateLimited;
        public bool Cacheable;
        public bool ProfileUnavailable;
        public int? Remaining;
        public ApiResult(string status) { Status = status; }
    }
    internal static class ApiJson
    {
        private static object Get(object parent, string key)
        {
            var dictionary = parent as Dictionary<string, object>;
            object value;
            return dictionary != null && dictionary.TryGetValue(key, out value) ? value : null;
        }
        private static long? Number(object parent, string key)
        {
            object value = Get(parent, key);
            long number;
            return value != null && Int64.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number >= 0 ? (long?)number : null;
        }
        public static ApiResult Parse(string json)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 2097152, RecursionLimit = 64 };
            object root = serializer.DeserializeObject(json);
            object success = Get(root, "success");
            if (!(success is bool)) return new ApiResult("Resposta inválida");
            if (!(bool)success) return new ApiResult("Perfil indisponível") { Cacheable = true, ProfileUnavailable = true };
            object response = Get(root, "response");
            if (!(response is Dictionary<string, object>)) return new ApiResult("Resposta inválida");
            object allStats = Get(response, "stats");
            var profile = new Profile {
                Clan = Get(Get(response, "clan"), "tag") as string ?? "",
                ClanColor = Get(Get(response, "clan"), "tag_color") as string ?? "",
                RankColor = Get(Get(response, "rank_tag"), "color") as string ?? ""
            };
            for (int i = 0; i < Mode.All.Length; i++)
            {
                Mode mode = Mode.All[i];
                object s = Get(allStats, mode.Group);
                string p = mode.Prefix;
                profile.Modes[i] = new Stats {
                    Level = Number(s, mode.LevelKey), LevelFormat = Get(Get(s, mode.LevelKey + "_badge"), "format") as string ?? "", Winstreak = Number(s, p + "winstreak"),
                    Wins = Number(s, p + "wins"), Losses = Number(s, p + "losses"),
                    Kills = Number(s, p + "kills"), Deaths = Number(s, p + "deaths"),
                    FinalKills = mode.Bedwars ? Number(s, p + "final_kills") : null,
                    FinalDeaths = mode.Bedwars ? Number(s, p + "final_deaths") : null
                };
            }
            return new ApiResult("OK") { Profile = profile, Cacheable = true };
        }
    }
    // One global rate budget; no account/IP rotation or bypass.
    // Faster initial burst, same conservative rolling limit as alpha.1.
    internal sealed class RequestBudget
    {
        public const int Parallelism = 4;
        public const int MaxPerMinute = 48;
        private readonly Queue<DateTime> starts = new Queue<DateTime>();
        private DateTime lastStart = DateTime.MinValue, pause = DateTime.MinValue, headerUntil = DateTime.MinValue;
        private int? headerRemaining;
        private void Expire(DateTime now)
        {
            while (starts.Count > 0 && now - starts.Peek() >= TimeSpan.FromSeconds(60)) starts.Dequeue();
            if (now >= headerUntil) headerRemaining = null;
        }
        public TimeSpan Wait(DateTime now)
        {
            Expire(now);
            DateTime until = pause;
            if (starts.Count >= MaxPerMinute && starts.Peek().AddSeconds(60) > until)
                until = starts.Peek().AddSeconds(60);
            if (headerRemaining.HasValue && headerRemaining.Value <= 0 && headerUntil > until)
                until = headerUntil;
            return until > now ? until - now : TimeSpan.Zero;
        }
        public bool TryStart(DateTime now, int inFlight)
        {
            if (inFlight >= Parallelism || Wait(now) > TimeSpan.Zero || now - lastStart < TimeSpan.FromMilliseconds(250))
                return false;
            starts.Enqueue(now);
            lastStart = now;
            if (headerRemaining.HasValue) headerRemaining = Math.Max(0, headerRemaining.Value - 1);
            return true;
        }
        public void Observe(ApiResult result, DateTime now, int remainingInFlight)
        {
            Expire(now);
            if (result.Wait > TimeSpan.Zero)
            {
                // Protect against invalid or overflowed server times.
                DateTime until = result.Wait >= DateTime.MaxValue - now ? DateTime.MaxValue : now.Add(result.Wait);
                if (until > pause) pause = until;
            }
            if (result.Remaining.HasValue)
            {
                int available = Math.Max(0, result.Remaining.Value - Math.Max(0, remainingInFlight));
                if (!headerRemaining.HasValue) { headerRemaining = available; headerUntil = now.AddSeconds(60); }
                else headerRemaining = Math.Min(headerRemaining.Value, available);
            }
        }
        public int? ServerRemaining(DateTime now) { Expire(now); return headerRemaining; }
    }
    internal sealed class MushApi : IDisposable
    {
        private readonly HttpClient client;
        public MushApi()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = RequestBudget.Parallelism;
            client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate });
            client.Timeout = TimeSpan.FromSeconds(12);
            client.MaxResponseContentBufferSize = 2097152;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("KCOverlayNativeWin7/2.0");
        }
        private static TimeSpan WaitTime(HttpResponseMessage response)
        {
            var retry = response.Headers.RetryAfter;
            TimeSpan wait = retry != null && retry.Delta.HasValue ? retry.Delta.Value :
                retry != null && retry.Date.HasValue ? retry.Date.Value - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(60);
            return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait;
        }
        public async Task<ApiResult> Fetch(string name, CancellationToken token)
        {
            if (!LogParser.ValidNick(name)) return new ApiResult("Nick inválido");
            try
            {
                using (var response = await client.GetAsync("https://mush.com.br/api/player/" + Uri.EscapeDataString(name), token).ConfigureAwait(false))
                {
                    ApiResult result;
                    if ((int)response.StatusCode == 429)
                        result = new ApiResult("Limite da API") { RateLimited = true, Wait = WaitTime(response) };
                    else if (response.StatusCode == HttpStatusCode.NotFound)
                        result = new ApiResult("Perfil não encontrado") { Cacheable = true, ProfileUnavailable = true };
                    else if (!response.IsSuccessStatusCode)
                        result = new ApiResult("HTTP " + (int)response.StatusCode);
                    else
                    {
                        try { result = ApiJson.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)); }
                        catch (Exception) { result = new ApiResult("Resposta inválida"); }
                    }
                    IEnumerable<string> remaining;
                    int count;
                    if (response.Headers.TryGetValues("x-ratelimit-remaining", out remaining) && Int32.TryParse(remaining.FirstOrDefault(), out count) && count >= 0)
                    {
                        result.Remaining = count;
                        if (count == 0 && result.Wait == TimeSpan.Zero) result.Wait = WaitTime(response);
                    }
                    if (response.Headers.RetryAfter != null && result.Wait == TimeSpan.Zero) result.Wait = WaitTime(response);
                    return result;
                }
            }
            catch (OperationCanceledException) { return new ApiResult(token.IsCancellationRequested ? "Cancelado" : "Tempo esgotado"); }
            catch (HttpRequestException) { return new ApiResult("Falha de rede/TLS"); }
            catch (Exception) { return new ApiResult("Resposta inválida"); }
        }
        public void Dispose() { client.Dispose(); }
    }
}
