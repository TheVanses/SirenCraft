using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SirenCraft.Core;
using SirenCraft.Solver;

// craft-solver-bench（MIT，github.com/icexiv/craft-solver-bench）的适配器：标准输入一行一问，标准输出一行一答。
// 用法: sirencraft-bench [--depth 2]
var depth = args is ["--depth", var d] ? int.Parse(d) : 2;
var root = Path.Combine(AppContext.BaseDirectory, "data");
var data = new GameData(root);
var planner = new Planner(ValueNet.Load(Path.Combine(root, "solver", "expert.net"))) { Inner = 2, TimePrice = Planner.UsualTimePrice };
var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
Advisor? advisor = null;
while (input.ReadLine() is { } line)
{
    using var message = JsonDocument.Parse(line);
    var m = message.RootElement;
    var id = m.TryGetProperty("req_id", out var x) ? x.GetInt64() : 0;
    object reply;
    try
    {
        switch (m.GetProperty("op").GetString())
        {
            case "hello":
                reply = new { ok = true, solver_id = "sirencraft", solver_name = $"SirenCraft ({depth}-ply)", mode = "step", device = "cpu", supported_actions = ActionInfo.All.ToArray().Select(a => Name(a.Action)), version = "1", error = (string?)null };
                break;
            case "episode_start":
                advisor = Start(m.GetProperty("case"));
                reply = new { req_id = id, ok = true, supported = true, prepare_wall_ms = 0.0 };
                break;
            case "step":
                var clock = Stopwatch.StartNew();
                var action = advisor!.Decide(Read(m.GetProperty("state")));
                reply = new { req_id = id, ok = true, action = Name(action), solve_wall_us = (long)clock.Elapsed.TotalMicroseconds };
                break;
            case "shutdown":
                output.WriteLine("{\"ok\":true}");
                return;
            default:
                reply = new { req_id = id, ok = true };
                break;
        }
    }
    catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException)
    {
        reply = new { req_id = id, ok = false, error = e.Message };
    }
    output.WriteLine(JsonSerializer.Serialize(reply));
}

Advisor Start(JsonElement c)
{
    var (r, p) = (c.GetProperty("recipe"), c.GetProperty("crafter"));
    int P(string n) => p.GetProperty(n).GetInt32();
    var target = r.GetProperty("target_quality").GetInt32();
    // 有必要品质的只冲它；其他的和插件一样，够不到最高档时退一档
    var recipe = data.Recipes[c.GetProperty("recipe_id").GetInt32()];
    if (recipe.RequiredQuality > 0) recipe = recipe with { RequiredQuality = target };
    // 评测集给的是最终面板，已含专家加成
    var crafter = Crafter.FromTotal(new(P("craftsmanship"), P("control"), P("max_cp")), P("level"), p.GetProperty("specialist").GetBoolean(), p.GetProperty("manipulation").GetBoolean(), p.GetProperty("splendorous_good_bonus").GetBoolean());
    var odds = new double[Enum.GetValues<Condition>().Length];
    foreach (var o in r.GetProperty("condition_probs").EnumerateObject()) odds[(int)Enum.Parse<Condition>(o.Name)] = o.Value.GetDouble();
    var total = odds.Sum();
    // 宇宙探索的限定技能按题目给的次数算
    int? Charges(string n) => r.TryGetProperty(n, out var v) ? v.GetInt32() : null;
    var spec = CraftFactory.Create(data, recipe, crafter).With([.. odds.Select(o => o / total)], miracles: Charges("material_miracle_charges"), steadyHands: Charges("stellar_steady_hand_charges"));
    if (spec.MaxProgress != r.GetProperty("max_progress").GetInt32() || spec.MaxQuality != r.GetProperty("max_quality").GetInt32() || spec.BaseProgress != P("base_progress") || spec.BaseQuality != P("base_quality"))
        throw new ArgumentException($"{recipe.Id} 数值和评测集不同");
    return new Advisor(planner, recipe, spec, target, depth);
}

static string Name(CraftAction a) => a switch { CraftAction.SteadyHand => "StellarSteadyHand", CraftAction.MastersMend => "MasterMend", _ => a.ToString() };

static CraftState Read(JsonElement s)
{
    var b = s.GetProperty("buffs");
    byte N(string n) => b.GetProperty(n).GetByte();
    bool Is(string n) => b.GetProperty(n).GetBoolean();
    return new CraftState
    {
        Progress = s.GetProperty("progress").GetInt32(), Quality = s.GetProperty("quality").GetInt32(), Durability = s.GetProperty("durability").GetInt16(), CP = s.GetProperty("cp").GetInt16(),
        Step = s.GetProperty("step").GetInt16(), Condition = Enum.Parse<Condition>(s.GetProperty("condition").GetString()!),
        Combo = b.GetProperty("combo").GetString() switch { "BasicTouch" => Combo.BasicTouch, "StandardTouch" => Combo.StandardTouch, _ => Combo.None },
        InnerQuiet = N("inner_quiet"), WasteNot = N("waste_not"), Manipulation = N("manipulation"), GreatStrides = N("great_strides"), Innovation = N("innovation"), Veneration = N("veneration"),
        MuscleMemory = N("muscle_memory"), FinalAppraisal = N("final_appraisal"), Expedience = Is("expedience") ? (byte)1 : (byte)0,
        TrainedPerfectionReady = Is("trained_perfection_available"), TrainedPerfectionActive = Is("trained_perfection_active"),
        HeartAndSoulReady = Is("heart_and_soul_available"), HeartAndSoulActive = Is("heart_and_soul_active"), QuickInnovationLeft = Is("quick_innovation_available") ? (byte)1 : (byte)0, CarefulObservationLeft = N("careful_observation_charges"),
        SteadyHand = s.GetProperty("steady_hand_left").GetByte(), SteadyHandLeft = s.GetProperty("steady_hand_charges").GetByte(),
        MaterialMiracleMs = s.GetProperty("material_miracle_left").GetInt32() * 1000, MaterialMiracleLeft = s.GetProperty("material_miracle_charges").GetByte(),
    };
}
