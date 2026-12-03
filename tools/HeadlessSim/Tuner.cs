using System.Diagnostics;
using System.Text.Json;

/// <summary>
/// 策略調參：固定一組種子（共同隨機數），對參數做座標式爬山。
/// 每個候選參數由「每個角色一個子程序」平行評估；子程序崩潰時重試一次。
/// </summary>
static class Tuner
{
    public static async Task<Policy> Tune(IReadOnlyList<string> chars, int runsPerChar, int iters, Policy start, string outPath, int seedBase)
    {
        var best = start.Clone();
        var (bestScore, bestDetail, bestRuns) = await Evaluate(chars, runsPerChar, seedBase, best);
        Console.WriteLine($"[tune] start score={bestScore:F2} {bestDetail}");
        var step = Policy.Spec.ToDictionary(kv => kv.Key, kv => (kv.Value.hi - kv.Value.lo) * 0.2);
        var rng = new Random(seedBase ^ RunSim.StableHash(string.Join(",", chars)));   // per-character parameter order
        var keys = Policy.Spec.Keys.ToList();
        var log = new List<string>();
        for (int it = 1; it <= iters; it++)
        {
            var k = keys[rng.Next(keys.Count)];
            var (_, lo, hi) = Policy.Spec[k];
            double dir = rng.Next(2) == 0 ? -1 : 1;
            var cand = best.Clone();
            cand.P[k] = Math.Clamp(best[k] + dir * step[k], lo, hi);
            if (Math.Abs(cand[k] - best[k]) < 1e-9) cand.P[k] = Math.Clamp(best[k] - dir * step[k], lo, hi);
            var sw = Stopwatch.StartNew();
            var (score, detail, runs) = await Evaluate(chars, runsPerChar, seedBase, cand);
            // 配對檢定：同角色同種子相減；改善需超過 2 個標準誤才接受，避免追逐雜訊
            var diffs = runs.Keys.Intersect(bestRuns.Keys).Select(key => runs[key] - bestRuns[key]).ToList();
            double md = diffs.Count > 0 ? diffs.Average() : 0;
            double se = diffs.Count > 1 ? Math.Sqrt(diffs.Sum(d => (d - md) * (d - md)) / (diffs.Count - 1) / diffs.Count) : double.PositiveInfinity;
            bool accept = md > 2 * se;
            var line = $"[tune {it}/{iters}] {k}: {best[k]:G4} -> {cand[k]:G4}  score {score:F2} vs {bestScore:F2} paired {md:+0.00;-0.00}±{se:F2} {(accept ? "ACCEPT" : "reject")}  {detail} ({sw.Elapsed.TotalSeconds:F0}s)";
            Console.WriteLine(line);
            log.Add(line);
            if (accept)
            {
                best = cand; bestScore = score; bestDetail = detail; bestRuns = runs;
                step[k] *= 1.2;
                best.Save(outPath);
            }
            else step[k] *= 0.7;
        }
        best.Save(outPath);
        File.WriteAllLines(Path.ChangeExtension(outPath, ".log"), log);
        Console.WriteLine($"[tune] done score={bestScore:F2} {bestDetail}; saved {outPath}");
        return best;
    }

    /// <summary>每個角色一個子程序執行 run 模式，彙總平均分數。</summary>
    public static async Task<(double score, string detail, Dictionary<string, double> runs)> Evaluate(IReadOnlyList<string> chars, int runs, int seedBase, Policy p)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "manosaba_headless_tune", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var policyPath = Path.Combine(tmp, "policy.json");
        p.Save(policyPath);
        using var gate = new SemaphoreSlim(Environment.ProcessorCount);
        var tasks = chars.Select(async c =>
        {
            await gate.WaitAsync();
            try { return await RunChild(c, runs, seedBase, policyPath, Path.Combine(tmp, c + ".json")); }
            finally { gate.Release(); }
        }).ToList();
        var parts = await Task.WhenAll(tasks);
        try { Directory.Delete(tmp, true); } catch { }
        int expected = chars.Count * runs;
        var byKey = parts.SelectMany(x => x.scores).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.First().Value);
        // 缺少的結果（子程序崩潰兩次）以 0 分計，避免偏好會讓程式崩潰的參數
        double score = byKey.Values.Sum() / expected;
        var runsList = parts.SelectMany(x => x.runs).ToList();
        string detail = Objective == "bench" ? $"bench {byKey.Values.DefaultIfEmpty().Average():F2} ({byKey.Count} decks)" : Summary(runsList);
        return (score, detail + (byKey.Count < expected ? $", missing {expected - byKey.Count}" : ""), byKey);
    }

    /// <summary>調參目標：bench（隨機牌組試煉，低變異）或 runs（完整一局）。</summary>
    public static string Objective = "bench";

    static async Task<(Dictionary<string, double> scores, List<RunResult> runs)> RunChild(string character, int runs, int seedBase, string policyPath, string jsonPath)
    {
        var dll = typeof(Tuner).Assembly.Location;
        string mode = Objective == "bench" ? "bench" : "run";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var psi = new ProcessStartInfo("dotnet", $"\"{dll}\" {mode} {character} --runs {runs} --seed {seedBase} --policy \"{policyPath}\" --json \"{jsonPath}\" --asc {RunSim.Ascension} --no-char-policy")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var proc = Process.Start(psi)!;
            var so = proc.StandardOutput.ReadToEndAsync();
            var se = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();
            await Task.WhenAll(so, se);
            if (File.Exists(jsonPath))
            {
                var text = File.ReadAllText(jsonPath);
                if (mode == "bench")
                {
                    var d = JsonSerializer.Deserialize<Dictionary<string, double>>(text);
                    if (d != null) return (d, new());
                }
                else
                {
                    var list = JsonSerializer.Deserialize<List<RunResult>>(text, new JsonSerializerOptions { IncludeFields = true });
                    if (list != null) return (list.ToDictionary(r => r.Character + "|" + r.Seed, r => r.Score), list);
                }
            }
            Console.WriteLine($"    [child {character} attempt {attempt + 1} failed, exit {proc.ExitCode}]");
        }
        return (new(), new());
    }

    public static string Summary(IReadOnlyList<RunResult> rs) => rs.Count == 0 ? "no results" :
        $"win {rs.Count(r => r.Won)}/{rs.Count}, floor {rs.Average(r => r.Floor):F1}, bosses {rs.Average(r => r.BossesKilled):F2}, errors {rs.Sum(r => r.Errors)}";
}
