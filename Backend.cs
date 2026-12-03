// ClaudeGo - Backend: profile.env, OpenCode Go API calls and the JSON handlers behind /api/*.
// C# 5 (the compiler that ships with Windows): no $"", no ?., no nameof, no expression-bodied members.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ClaudeGo
{
    /// <summary>A JSON answer for the page: HTTP status + serialized body.</summary>
    sealed class ApiResult
    {
        public readonly int Status;
        public readonly string Json;
        public ApiResult(int status, object body)
        {
            Status = status;
            Json = body as string ?? Backend.Json.Serialize(body);
        }
    }

    sealed class ApiException : Exception
    {
        public readonly int Status;
        public ApiException(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>Response from opencode.ai: status, parsed JSON (may be null) and raw text.</summary>
    sealed class Upstream
    {
        public int Status;
        public Dictionary<string, object> Body;
        public string Text;
    }

    sealed class Backend
    {
        public const string ApiBase = "https://opencode.ai";
        public const string BaseUrl = "https://opencode.ai/inference/go/anthropic";

        public static readonly JavaScriptSerializer Json = CreateSerializer();
        static JavaScriptSerializer CreateSerializer()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            s.RecursionLimit = 256;
            return s;
        }

        // \A ... \z (not ^ ... $): $ would also accept a trailing newline, which could inject a line.
        public static readonly Regex ModelRe = new Regex(@"\A[A-Za-z0-9._\-\[\]]{1,80}\z");
        public static readonly Regex KeyRe = new Regex(@"\A[A-Za-z0-9_\-]{10,200}\z");
        static readonly Regex EnvLineRe = new Regex(@"^([A-Z_][A-Z0-9_]*)=(.*)$");

        // profile.env keys, in the order they are written for a new file.
        public static readonly string[] EnvKeys = { "GO_API_KEY", "GO_MODEL", "GO_SONNET", "GO_HAIKU", "GO_SUBAGENT", "GO_SKIP_PERMISSIONS" };
        // Defaults when a fresh key is saved and no models are set yet.
        public const string DefaultModel = "kimi-k3.1-pro";
        public const string DefaultSonnet = "glm-5.3";
        public const string DefaultHaiku = "deepseek-v4.1-flash";
        public const string DefaultSubagent = "glm-5.3";
        // Plan detection prefers this cheap model (known to report billing_source); else the cheapest one.
        const string PlanProbeModel = "hy4-flash";

        static readonly string[][] RoleFields =
        {
            new[] { "model", "GO_MODEL" }, new[] { "sonnet", "GO_SONNET" },
            new[] { "haiku", "GO_HAIKU" }, new[] { "subagent", "GO_SUBAGENT" },
        };

        static readonly HttpClient Http = CreateHttp();
        static HttpClient CreateHttp()
        {
            var h = new HttpClientHandler();
            h.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            h.UseCookies = false;
            var c = new HttpClient(h);
            c.Timeout = System.Threading.Timeout.InfiniteTimeSpan;   // per request, see GoFetch
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ClaudeGo/" + Program.Version);
            c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
            return c;
        }

        public readonly string Home;
        public readonly bool Demo;
        public readonly Installer Installer;
        public readonly DemoData DemoState;   // only in demo mode

        List<Dictionary<string, object>> catalog;
        DateTime catalogAt = DateTime.MinValue;
        string catalogKey;
        string planKey, planTier;
        DateTime planAt = DateTime.MinValue;

        public Backend(string home, bool customHome, bool demo)
        {
            Home = home;
            Demo = demo;
            Installer = new Installer(home, customHome);
            if (demo) DemoState = new DemoData();
        }

        public string EnvFile { get { return Path.Combine(Home, ".claude-go", "profile.env"); } }

        // ---- profile.env --------------------------------------------------------------------------

        public Dictionary<string, string> ReadEnv()
        {
            if (Demo) return new Dictionary<string, string>(DemoState.Env);
            return ReadEnvFile(EnvFile);
        }

        public static Dictionary<string, string> ReadEnvFile(string file)
        {
            var env = new Dictionary<string, string>();
            if (!File.Exists(file)) return env;
            foreach (var raw in File.ReadAllText(file, Encoding.UTF8).Split('\n'))
            {
                var m = EnvLineRe.Match(raw.TrimEnd('\r').TrimStart('﻿'));
                if (m.Success) env[m.Groups[1].Value] = m.Groups[2].Value.Trim();
            }
            return env;
        }

        /// <summary>Sets the given keys, keeps every other line as it is. LF endings, atomic replace.</summary>
        public void WriteEnv(Dictionary<string, string> updates)
        {
            foreach (var kv in updates)
                if (kv.Value.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new ApiException(400, "Invalid value for " + kv.Key);
            if (Demo)
            {
                foreach (var kv in updates) DemoState.Env[kv.Key] = kv.Value;
                return;
            }
            string file = EnvFile;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var lines = new List<string>();
            if (File.Exists(file))
            {
                string text = File.ReadAllText(file, Encoding.UTF8).TrimStart('﻿');
                lines.AddRange(text.Replace("\r\n", "\n").Split('\n'));
                if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
            }
            else
            {
                lines.Add("# claudego profile - edited by the ClaudeGo app. One KEY=VALUE per line, no spaces.");
            }
            var done = new HashSet<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                var m = EnvLineRe.Match(lines[i]);
                if (!m.Success) continue;
                string k = m.Groups[1].Value;
                // every line for the key: readers (bash, cmd, ReadEnvFile) all take the last one
                if (updates.ContainsKey(k)) { lines[i] = k + "=" + updates[k]; done.Add(k); }
            }
            foreach (var k in EnvKeys) if (updates.ContainsKey(k) && !done.Contains(k)) { lines.Add(k + "=" + updates[k]); done.Add(k); }
            foreach (var kv in updates) if (!done.Contains(kv.Key)) lines.Add(kv.Key + "=" + kv.Value);

            string tmp = file + ".tmp";
            File.WriteAllText(tmp, string.Join("\n", lines) + "\n", new UTF8Encoding(false));   // LF: bash sources this file
            if (File.Exists(file))
            {
                try { File.Replace(tmp, file, null); }
                catch (IOException) { File.Copy(tmp, file, true); File.Delete(tmp); }
            }
            else File.Move(tmp, file);
        }

        public static string Mask(string k)
        {
            if (string.IsNullOrEmpty(k)) return "";
            if (k.Length < 12) return "…";
            return k.Substring(0, 6) + "…" + k.Substring(k.Length - 4);
        }

        static string Val(Dictionary<string, string> env, string key)
        {
            string v;
            return env.TryGetValue(key, out v) && v != null ? v : "";
        }

        // ---- upstream -----------------------------------------------------------------------------

        public static async Task<Upstream> GoFetch(string method, string path, string key, object body,
            Dictionary<string, string> headers, int timeoutMs)
        {
            using (var cts = new CancellationTokenSource(timeoutMs))
            using (var req = new HttpRequestMessage(new HttpMethod(method), ApiBase + path))
            {
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                if (headers != null) foreach (var h in headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
                if (body != null) req.Content = new StringContent(Json.Serialize(body), Encoding.UTF8, "application/json");
                using (var res = await Http.SendAsync(req, cts.Token).ConfigureAwait(false))
                {
                    var up = new Upstream();
                    up.Status = (int)res.StatusCode;
                    up.Text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                    try { up.Body = Json.DeserializeObject(up.Text) as Dictionary<string, object>; } catch { up.Body = null; }
                    return up;
                }
            }
        }

        /// <summary>Walks nested JSON dictionaries: Get(obj, "a", "b").</summary>
        public static object Get(object o, params string[] path)
        {
            foreach (var p in path)
            {
                var d = o as IDictionary<string, object>;
                if (d == null || !d.TryGetValue(p, out o)) return null;
            }
            return o;
        }

        static string Str(object o) { return o == null ? null : Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture); }
        static double? Num(object o)
        {
            if (o == null || o is string || o is bool) return null;
            try { return Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
        }
        static bool Truthy(object o) { return o is bool && (bool)o; }

        static string UpstreamError(Upstream r)
        {
            object err = Get(r.Body, "error");
            string msg = Str(Get(err, "message")) ?? Str(Get(err, "type")) ?? (err is string ? (string)err : null);
            if (!string.IsNullOrEmpty(msg)) return msg;
            string t = (r.Text ?? "").Trim();
            return t.Length > 300 ? t.Substring(0, 300) : t;
        }

        /// <summary>Turns a raw /zen/go/v1/models answer into the rows the UI needs.</summary>
        public static List<Dictionary<string, object>> MapCatalog(Dictionary<string, object> raw)
        {
            var list = new List<Dictionary<string, object>>();
            var data = Get(raw, "data") as IEnumerable;
            if (data == null) return list;
            foreach (var item in data)
            {
                var m = item as Dictionary<string, object>;
                if (m == null) continue;
                string api = Str(Get(m, "recommended_api"));
                if (api == "systemone" || api == "embeddings") continue;
                string id = Str(Get(m, "id"));
                if (string.IsNullOrEmpty(id)) continue;
                var mult = Get(m, "cost", "multipliers") as ICollection;
                bool images = false;
                var inputs = Get(m, "modalities", "input") as IEnumerable;
                if (inputs != null) foreach (var x in inputs) if (Str(x) != null && Str(x).Contains("image")) images = true;
                var row = new Dictionary<string, object>();
                row["id"] = id;
                row["name"] = Str(Get(m, "name")) ?? id;
                row["description"] = Str(Get(m, "description")) ?? "";
                row["context"] = Num(Get(m, "limit", "context"));
                row["output"] = Num(Get(m, "limit", "output"));
                row["priceIn"] = Num(Get(m, "cost", "text", "input", "price"));
                row["priceOut"] = Num(Get(m, "cost", "text", "output", "price"));
                row["priceCache"] = Num(Get(m, "cost", "text", "input", "cache", "read"));
                row["peak2x"] = mult != null && mult.Count > 0;
                row["images"] = images;
                row["reasoning"] = Truthy(Get(m, "capabilities", "reasoning", "supported"));
                row["nativeApi"] = api;
                row["budget"] = Budget(Get(m, "go", "monthly_usage"));   // {go, go-plus, go-teams} USD/month, null = free
                row["featured"] = Truthy(Get(m, "go", "featured"));
                row["limitedRegions"] = Truthy(Get(m, "go", "limited_regions"));
                row["released"] = Str(Get(m, "release_date"));
                list.Add(row);
            }
            return list;
        }

        static readonly string[] PlanTiers = { "go", "go-plus", "go-teams" };

        /// <summary>Only the known plan keys, as numbers (or null): nothing from upstream reaches the page as markup.</summary>
        static Dictionary<string, object> Budget(object raw)
        {
            if (raw == null) return null;   // free model
            var d = new Dictionary<string, object>();
            foreach (var t in PlanTiers) d[t] = Num(Get(raw, t));
            return d;
        }

        async Task<List<Dictionary<string, object>>> GetCatalog(string key, bool refresh)
        {
            if (Demo) return DemoState.Catalog();
            if (!refresh && catalog != null && catalogKey == key && DateTime.UtcNow - catalogAt < TimeSpan.FromMinutes(10)) return catalog;
            var r = await GoFetch("GET", "/zen/go/v1/models", key, null, null, 20000).ConfigureAwait(false);
            if (r.Status != 200) throw new ApiException(502, "Model list unavailable (Go API " + r.Status + "): " + UpstreamError(r));
            catalog = MapCatalog(r.Body);
            catalogAt = DateTime.UtcNow;
            catalogKey = key;
            return catalog;
        }

        static Dictionary<string, string> AnthropicHeaders(string session)
        {
            var h = new Dictionary<string, string>();
            h["anthropic-version"] = "2023-06-01";
            h["x-opencode-session"] = session;
            return h;
        }

        static object MessageBody(string model, int maxTokens, string prompt)
        {
            var msg = new Dictionary<string, object>();
            msg["role"] = "user";
            msg["content"] = prompt;
            var b = new Dictionary<string, object>();
            b["model"] = model;
            b["max_tokens"] = maxTokens;
            b["messages"] = new object[] { msg };
            return b;
        }

        // ---- routing ------------------------------------------------------------------------------

        static Dictionary<string, object> Err(string message)
        {
            var d = new Dictionary<string, object>();
            d["error"] = message;
            return d;
        }

        public async Task<ApiResult> Handle(string method, string path, string query, string body)
        {
            try
            {
                return await Route(method, path, query ?? "", body).ConfigureAwait(false);
            }
            catch (ApiException e) { return new ApiResult(e.Status, Err(e.Message)); }
            catch (OperationCanceledException) { return new ApiResult(504, Err("OpenCode did not answer in time.")); }
            catch (HttpRequestException e)
            {
                string m = e.InnerException != null ? e.InnerException.Message : e.Message;
                return new ApiResult(502, Err("Network error: " + m));
            }
            catch (Exception e) { return new ApiResult(500, Err(e.Message)); }
        }

        static Dictionary<string, object> ParseBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return new Dictionary<string, object>();
            if (body.Length > 100000) throw new ApiException(413, "Request too large");
            try
            {
                var d = Json.DeserializeObject(body) as Dictionary<string, object>;
                if (d == null) throw new ApiException(400, "Expected a JSON object");
                return d;
            }
            catch (ArgumentException) { throw new ApiException(400, "Bad JSON"); }
            catch (InvalidOperationException) { throw new ApiException(400, "Bad JSON"); }
        }

        async Task<ApiResult> Route(string method, string path, string query, string body)
        {
            var env = ReadEnv();
            string key = Val(env, "GO_API_KEY");
            bool get = method == "GET", post = method == "POST";

            if (get && path == "/api/state") return new ApiResult(200, State(env));

            if (get && path == "/api/usage")
            {
                if (key == "") throw new ApiException(400, "No API key set");
                if (Demo) return new ApiResult(200, DemoState.Usage());
                var r = await GoFetch("GET", "/inference/go/v1/usage", key, null, null, 20000).ConfigureAwait(false);
                if (r.Status == 200 && r.Body != null) return new ApiResult(200, r.Body);
                if (r.Status == 401) throw new ApiException(502, "OpenCode rejected the saved key (401). Paste a new one below.");
                if (r.Status == 403) throw new ApiException(502, "This key has no Go subscription (403).");
                throw new ApiException(502, "Go API " + r.Status + ": " + UpstreamError(r));
            }

            if (get && path == "/api/models")
            {
                if (key == "") throw new ApiException(400, "No API key set");
                bool refresh = query.Contains("refresh=1");
                var d = new Dictionary<string, object>();
                d["models"] = await GetCatalog(key, refresh).ConfigureAwait(false);
                return new ApiResult(200, d);
            }

            if (get && path == "/api/plan")
            {
                if (key == "") throw new ApiException(400, "No API key set");
                var d = new Dictionary<string, object>();
                d["tier"] = Demo ? "go" : await DetectPlan(key).ConfigureAwait(false);
                return new ApiResult(200, d);
            }

            if (!post) throw new ApiException(404, "not found");
            var b = ParseBody(body);

            if (path == "/api/models")
            {
                var updates = new Dictionary<string, string>();
                foreach (var f in RoleFields)
                {
                    object v;
                    if (!b.TryGetValue(f[0], out v) || v == null) continue;
                    string s = Str(v);
                    if (!ModelRe.IsMatch(s)) throw new ApiException(400, "Invalid model id for " + f[0]);
                    updates[f[1]] = s;
                }
                if (updates.Count > 0) WriteEnv(updates);
                return Ok();
            }

            if (path == "/api/key")
            {
                string k = (Str(Get(b, "key")) ?? "").Trim();
                if (!KeyRe.IsMatch(k)) throw new ApiException(400, "That does not look like an API key (letters, digits, _ and - only).");
                object usage;
                if (Demo) usage = DemoState.Usage();
                else
                {
                    var r = await GoFetch("GET", "/inference/go/v1/usage", k, null, null, 20000).ConfigureAwait(false);   // verify before saving
                    if (r.Status == 401) throw new ApiException(400, "OpenCode rejected this key (401 - invalid key). Not saved.");
                    if (r.Status == 403) throw new ApiException(400, "The key is valid but has no OpenCode Go subscription (403). Not saved.");
                    if (r.Status != 200) throw new ApiException(502, "Could not verify the key (Go API " + r.Status + "). Not saved.");
                    usage = r.Body;
                }
                var updates = new Dictionary<string, string>();
                updates["GO_API_KEY"] = k;
                // Fill each empty role with a default, checked against the live catalog when it is reachable.
                var defaults = await Defaults(k).ConfigureAwait(false);
                foreach (var kv in defaults) if (Val(env, kv.Key) == "") updates[kv.Key] = kv.Value;
                if (!env.ContainsKey("GO_SKIP_PERMISSIONS")) updates["GO_SKIP_PERMISSIONS"] = "0";
                WriteEnv(updates);
                planKey = null; planTier = null;
                var d = new Dictionary<string, object>();
                d["ok"] = true;
                d["keyMasked"] = Demo ? DemoData.MaskedKey : Mask(k);
                d["usage"] = Get(usage, "usage") != null ? usage : null;
                return new ApiResult(200, d);
            }

            if (path == "/api/test")
            {
                string model = Str(Get(b, "model")) ?? "";
                if (!ModelRe.IsMatch(model)) throw new ApiException(400, "Invalid model id");
                if (key == "") throw new ApiException(400, "No API key set");
                if (Demo) return new ApiResult(200, await DemoState.Test(model).ConfigureAwait(false));
                var sw = Stopwatch.StartNew();
                var r = await GoFetch("POST", "/inference/go/anthropic/v1/messages", key,
                    MessageBody(model, 400, "Reply with exactly: OK"),
                    AnthropicHeaders("claudego-test-" + DateTime.UtcNow.Ticks), 90000).ConfigureAwait(false);
                long ms = sw.ElapsedMilliseconds;
                string src = Str(Get(r.Body, "usage", "opencode", "billing_source"));
                if (!string.IsNullOrEmpty(src)) { planKey = key; planTier = src; planAt = DateTime.UtcNow; }
                var d = new Dictionary<string, object>();
                d["ms"] = ms;
                if (r.Status != 200)
                {
                    d["ok"] = false;
                    d["status"] = r.Status;
                    d["error"] = UpstreamError(r);
                    return new ApiResult(200, d);
                }
                var sb = new StringBuilder();
                var content = Get(r.Body, "content") as IEnumerable;
                if (content != null)
                    foreach (var c in content)
                        if (Str(Get(c, "type")) == "text") sb.Append(Str(Get(c, "text")));
                string text = sb.ToString().Trim();
                d["ok"] = true;
                d["text"] = text == "" ? "(thinking only)" : text;
                d["usage"] = Get(r.Body, "usage");
                return new ApiResult(200, d);
            }

            if (path == "/api/settings")
            {
                object v;
                if (b.TryGetValue("skipPermissions", out v))
                {
                    if (!(v is bool)) throw new ApiException(400, "skipPermissions must be true or false");
                    var updates = new Dictionary<string, string>();
                    updates["GO_SKIP_PERMISSIONS"] = (bool)v ? "1" : "0";
                    WriteEnv(updates);
                }
                return Ok();
            }

            if (path == "/api/install")
            {
                bool share = !(Get(b, "share") is bool) || (bool)Get(b, "share");
                Dictionary<string, object> result;
                if (Demo) result = DemoState.Install(share);
                else result = Installer.Install(share, System.Windows.Forms.Application.ExecutablePath);
                var d = new Dictionary<string, object>();
                d["ok"] = true;
                d["result"] = result;
                d["install"] = InstallState();
                return new ApiResult(200, d);
            }

            if (path == "/api/uninstall")
            {
                var skipped = new List<string>();
                if (Demo) DemoState.Installed = false;
                else skipped = Installer.Uninstall();
                var d = new Dictionary<string, object>();
                d["ok"] = true;
                d["skipped"] = skipped;
                d["install"] = InstallState();
                return new ApiResult(200, d);
            }

            if (path == "/api/launch")
            {
                var st = InstallState();
                if (!Truthy(st["installed"])) throw new ApiException(400, "Install the claudego command first.");
                if (key == "") throw new ApiException(400, "No API key set");
                if (!Demo) Installer.Launch();
                var d = new Dictionary<string, object>();
                d["ok"] = true;
                d["demo"] = Demo;
                return new ApiResult(200, d);
            }

            throw new ApiException(404, "not found");
        }

        static ApiResult Ok()
        {
            var d = new Dictionary<string, object>();
            d["ok"] = true;
            return new ApiResult(200, d);
        }

        Dictionary<string, object> InstallState()
        {
            return Demo ? DemoState.InstallState() : Installer.State();
        }

        public Dictionary<string, object> State(Dictionary<string, string> env)
        {
            string key = Val(env, "GO_API_KEY");
            var d = new Dictionary<string, object>();
            d["keyMasked"] = key == "" ? "" : (Demo ? DemoData.MaskedKey : Mask(key));
            d["hasKey"] = key != "";
            d["envFile"] = Demo ? DemoData.FakeEnvFile : EnvFile;
            d["model"] = Val(env, "GO_MODEL");
            d["sonnet"] = Val(env, "GO_SONNET");
            d["haiku"] = Val(env, "GO_HAIKU");
            d["subagent"] = Val(env, "GO_SUBAGENT");
            d["skipPermissions"] = Val(env, "GO_SKIP_PERMISSIONS") == "1";
            d["install"] = InstallState();
            d["version"] = Program.Version;
            d["repo"] = Program.RepoUrl;
            d["demo"] = Demo;
            return d;
        }

        /// <summary>Default model per role. A default the catalog does not list is replaced: a featured (else
        /// any paid) model for main/sonnet/subagent, the cheapest paid one for background. If the catalog
        /// cannot be loaded, the built-in ids are used as they are.</summary>
        async Task<Dictionary<string, string>> Defaults(string key)
        {
            var d = new Dictionary<string, string>();
            d["GO_MODEL"] = DefaultModel;
            d["GO_SONNET"] = DefaultSonnet;
            d["GO_SUBAGENT"] = DefaultSubagent;
            d["GO_HAIKU"] = DefaultHaiku;
            List<Dictionary<string, object>> cat;
            try { cat = await GetCatalog(key, true).ConfigureAwait(false); }
            catch (Exception) { return d; }
            if (cat == null || cat.Count == 0) return d;
            var ids = new HashSet<string>(cat.Select(m => Str(m["id"])));
            var paid = cat.Where(m => m["budget"] != null && Num(m["priceOut"]).HasValue && Num(m["priceOut"]).Value > 0).ToList();
            if (paid.Count == 0) return d;
            var featured = paid.Where(m => Truthy(m["featured"])).ToList();
            string big = Str((featured.Count > 0 ? featured : paid).OrderByDescending(m => Num(m["priceOut"]).Value).First()["id"]);
            string small = Str(paid.OrderBy(m => Num(m["priceOut"]).Value).First()["id"]);
            foreach (var role in d.Keys.ToList())
                if (!ids.Contains(d[role])) d[role] = role == "GO_HAIKU" ? small : big;
            return d;
        }

        /// <summary>The plan tier is only reported on a real request (usage.opencode.billing_source):
        /// one 1-token call to a cheap model, cached per key.</summary>
        async Task<string> DetectPlan(string key)
        {
            if (planKey == key && (planTier != null || DateTime.UtcNow - planAt < TimeSpan.FromMinutes(10))) return planTier;
            string model = PlanProbeModel;
            try
            {
                var cat = await GetCatalog(key, false).ConfigureAwait(false);
                if (!cat.Any(m => Str(m["id"]) == PlanProbeModel))
                {
                    var cheapest = cat
                        .Where(m => m["budget"] != null && Num(m["priceOut"]).HasValue && Num(m["priceOut"]).Value > 0)
                        .OrderBy(m => Num(m["priceOut"]).Value).FirstOrDefault();
                    if (cheapest != null) model = Str(cheapest["id"]);
                }
            }
            catch (ApiException) { }
            var r = await GoFetch("POST", "/inference/go/anthropic/v1/messages", key, MessageBody(model, 1, "hi"),
                AnthropicHeaders("claudego-plan"), 30000).ConfigureAwait(false);
            planKey = key;
            planAt = DateTime.UtcNow;
            planTier = Str(Get(r.Body, "usage", "opencode", "billing_source"));
            if (planTier == "") planTier = null;
            return planTier;
        }

        // ---- --selftest -----------------------------------------------------------------------------

        /// <summary>Read-only check of the real setup. Never writes the key into the report.</summary>
        public static int RunSelfTest(string reportFile, string home, bool customHome)
        {
            var b = new Backend(home, customHome, false);
            var sb = new StringBuilder();
            string key = "";
            int code = 0;
            try
            {
                sb.AppendLine("ClaudeGo " + Program.Version + " self-test, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("Settings file: " + b.EnvFile);
                bool found = File.Exists(b.EnvFile);
                sb.AppendLine("Settings file found: " + (found ? "yes" : "no"));
                var env = b.ReadEnv();
                key = Val(env, "GO_API_KEY");
                sb.AppendLine("API key present: " + (key != "" ? "yes" : "no") + (key != "" && !KeyRe.IsMatch(key) ? " (unexpected format)" : ""));
                sb.AppendLine("Models: main=" + Val(env, "GO_MODEL") + ", sonnet=" + Val(env, "GO_SONNET") +
                              ", subagent=" + Val(env, "GO_SUBAGENT") + ", background=" + Val(env, "GO_HAIKU"));
                sb.AppendLine("Skip permission prompts: " + (Val(env, "GO_SKIP_PERMISSIONS") == "1" ? "on" : "off"));
                if (key != "")
                {
                    try
                    {
                        var sw = Stopwatch.StartNew();
                        var r = GoFetch("GET", "/inference/go/v1/usage", key, null, null, 20000).GetAwaiter().GetResult();
                        if (r.Status == 200)
                        {
                            var parts = new List<string>();
                            foreach (var w in new[] { "rolling", "weekly", "monthly" })
                                parts.Add(w + " " + Str(Get(r.Body, "usage", w, "percent")) + "%");
                            sb.AppendLine("Usage call: OK (HTTP 200, " + sw.ElapsedMilliseconds + " ms) - used: " + string.Join(", ", parts));
                        }
                        else { sb.AppendLine("Usage call: FAILED (HTTP " + r.Status + ")"); code = 1; }
                    }
                    catch (Exception e) { sb.AppendLine("Usage call: FAILED (" + e.GetBaseException().Message + ")"); code = 1; }
                    try
                    {
                        var sw = Stopwatch.StartNew();
                        var cat = b.GetCatalog(key, true).GetAwaiter().GetResult();
                        sb.AppendLine("Model catalog: " + cat.Count + " models (" + sw.ElapsedMilliseconds + " ms)");
                        foreach (var role in new[] { "GO_MODEL", "GO_SONNET", "GO_SUBAGENT", "GO_HAIKU" })
                        {
                            string id = Val(env, role);
                            if (id != "" && !cat.Any(m => Str(m["id"]) == id)) sb.AppendLine("  note: " + role + "=" + id + " is not in the catalog");
                        }
                    }
                    catch (Exception e) { sb.AppendLine("Model catalog: FAILED (" + e.GetBaseException().Message + ")"); code = 1; }
                }
                else code = 1;
                var st = b.Installer.State();
                sb.AppendLine("Install state:");
                foreach (var kv in st)
                {
                    var list = kv.Value as IEnumerable<string>;
                    sb.AppendLine("  " + kv.Key + ": " + (list != null ? "[" + string.Join(", ", list) + "]" : Convert.ToString(kv.Value)));
                }
            }
            catch (Exception e) { sb.AppendLine("ERROR: " + e.Message); code = 1; }
            string report = sb.ToString();
            if (key.Length > 0 && report.Contains(key)) report = report.Replace(key, "[key]");   // belt and braces
            File.WriteAllText(reportFile, report, new UTF8Encoding(false));
            return code;
        }
    }
}
