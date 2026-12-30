using SirenCraft.Core;
using SirenCraft.Solver;
using Encoder = SirenCraft.Solver.Encoder;

namespace SirenCraft.Training;

/// <summary>核对：梯度与数值差分一致。</summary>
public static class Checks
{
    /// <summary>网络存盘再读回，估值不变；文件里少一块输入时能读，且那一块权重为零。</summary>
    public static void SaveLoad(string path)
    {
        var net = new ValueNet();
        net.Randomize(7);
        net.Save(path);
        var same = ValueNet.Load(path).P.AsSpan().SequenceEqual(net.P);
        // 手工做一份没有第一块的旧文件
        var first = Encoder.Layout[0];
        var bytes = File.ReadAllBytes(path);
        var body = bytes.Length - ValueNet.Count * sizeof(float);
        using (var r = new BinaryReader(new MemoryStream(bytes)))
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write(r.ReadBytes(20)); w.Write(r.ReadInt32() - 1);
            r.ReadString(); r.ReadInt32();
            w.Write(r.ReadBytes(body - (int)r.BaseStream.Position));
            w.Write(bytes.AsSpan(body + first.Size * ValueNet.Wide * sizeof(float)));
        }
        var partial = ValueNet.Load(path).P;
        var head = first.Size * ValueNet.Wide;
        var ok = partial.AsSpan(0, head).IndexOfAnyExcept(0f) < 0 && partial.AsSpan(head).SequenceEqual(net.P.AsSpan(head));
        File.Delete(path);
        Console.WriteLine($"  存取：原样读回 {(same ? "一致" : "不一致！")}，缺一块输入 {(ok ? "正确补零" : "错误！")}");
    }

    /// <summary>每个本来会用的技能，禁掉后恰好多点亮自己那一格，而且落在“禁用技能”这一块里。</summary>
    public static void Bans(CraftSpec s)
    {
        s = s.With(miracles: 1, steadyHands: 1);
        var block = Encoder.Layout.First(b => b.Name == "禁用技能");
        HashSet<int> Lit(CraftSpec x) { var (i, w) = (new int[Encoder.MaxActive], new float[Encoder.MaxActive]); return [.. i[..Encoder.EncodeCraft(x, i, w)]]; }
        var plain = Lit(s);
        var seen = new HashSet<int>();
        var wrong = 0;
        foreach (var a in ActionInfo.All)
        {
            var more = Lit(s.With(banned: 1UL << (int)a.Action)).Except(plain).ToArray();
            var expected = s.Knows(a.Action) && a.Action != CraftAction.Manipulation ? 1 : 0;
            if (more.Length != expected || more.Any(i => i < block.Offset || i >= block.Offset + block.Size || !seen.Add(i))) wrong++;
        }
        var all = Lit(s.With(banned: ulong.MaxValue));
        Console.WriteLine($"  禁用技能：{seen.Count} 个各有一格，错 {wrong}；全禁点亮 {all.Count} 格，最大编号 {all.Max()} / {Encoder.Size}");
    }

    /// <summary>每个技能走一步，估出的用时必须正好是它自己的耗时加后续。</summary>
    public static void Time(CraftSpec s)
    {
        var p = new Planner(new ValueNet { TimeFactor = 0.9f });
        var st = Simulator.Initial(s) with { Step = 5, InnerQuiet = 10, HeartAndSoulActive = true };
        var bad = new List<string>();
        foreach (var info in ActionInfo.All)
        {
            if (Planner.KeepsCondition(s, info.Action) || Simulator.Check(s, st, info.Action) != ActionError.None || Simulator.SuccessRate(st, info.Action) < 1) continue;
            var next = p.Value(s, Planner.After(s, st, info.Action, true));
            var e = p.ValueOf(s, st, info.Action);
            if (Math.Abs(e.Seconds - next.Seconds - info.Seconds) > 1e-3 || Math.Abs(e.Value - next.Value * MathF.Pow(0.9f, info.Seconds / ValueNet.TimeStep)) > 1e-5) bad.Add(info.Name);
        }
        Console.WriteLine($"  用时：{(bad.Count == 0 ? "各技能都对得上" : "对不上 " + string.Join("、", bad))}");
    }

    public static void Gradient(CraftSpec s)
    {
        var net = new ValueNet();
        net.Randomize(3);
        var r = new Random(5);
        var data = Enumerable.Range(0, 64).Select(i => new Sample
        {
            Spec = s, Target = (float)r.NextDouble(), Seconds = (float)r.NextDouble() * 2,
            State = new CraftState { Progress = r.Next(s.MaxProgress), Quality = r.Next(s.MaxQuality + 1), Durability = (short)(5 * r.Next(1, 12)), CP = (short)r.Next(700), InnerQuiet = (byte)r.Next(11), Innovation = (byte)r.Next(5) },
        }).ToArray();
        var learner = new Learner(net, 1);
        var g = learner.GradientOf(data);
        var errors = new List<double>();
        foreach (var i in Enumerable.Range(0, ValueNet.Count).Where(i => Math.Abs(g[i]) > 0.02).OrderBy(_ => r.Next()).Take(400))
        {
            var keep = net.P[i];
            const float h = 0.004f;
            net.P[i] = keep + h; var up = learner.LossOf(data);
            net.P[i] = keep - h; var down = learner.LossOf(data);
            net.P[i] = keep;
            errors.Add(Math.Abs((up - down) / (2 * h) - g[i]) / Math.Abs(g[i]));
        }
        errors.Sort();
        Console.WriteLine($"  梯度：抽查 {errors.Count} 个参数，相对误差中位数 {errors[errors.Count / 2] * 100:0.00}%，最大 {errors[^1] * 100:0.00}%（ReLU 转折处会偏大）");
    }
}
