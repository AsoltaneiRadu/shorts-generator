using Arsenal.Rag;
using Arsenal.Tools;
using Arsenal.Tools.Rendering;

namespace Arsenal.Tests;

public sealed class FactGuardTests
{
    private static readonly Dictionary<string, Chunk> Chunks = new[]
    {
        Make("abrams", "M1 Abrams", "name: M1 Abrams\nmass: M1: 60 ST M1A1: 63 ST M1A2 SEPv3: 73.6 ST\nspeed: M1A1, road: 45 mph (governed)"),
        Make("maus", "Panzer VIII Maus", "weight: 188 t\nspeed: 20 km/h (maximum), 18 km/h (average road speed)"),
        Make("t34", "T-34", "weight: 26.5 t, 32.4 t (T-34-85)"),
        Make("m16", "M16 rifle", "weight: Unloaded: , 6.37 lb (M16A1) , 7.5 lb (M16A2 without magazine)"),
        Make("sr71", "Lockheed SR-71 Blackbird", "empty weight lb: 67500\nmax speed mach: 3.3"),
        Make("x15", "North American X-15", "The X-15's highest speed, 4,520 miles per hour (7,274 km/h), was achieved on 3 October 1967, at Mach 6.7."),
        Make("air", "Lockheed SR-71 Blackbird", "It cruised above Mach 3 in level flight, with 54% of thrust from the intake. Armor of 9.8 in (250 mm)."),
        Make("rcs", "Lockheed F-117 Nighthawk", "The F-117 has an RCS around 0.001 m2 (0.0108 sq ft). Its design came from 1970s computers."),
        Make("a7", "M109 howitzer", "Weighing 78,000 lb (35,000 kg), the M109A7 is heavier.", "M109A7")
    }.ToDictionary(c => c.Id);

    private static readonly FactGuard Guard = new(Chunks, ["M1 Abrams", "Leopard 2", "T-34", "Panzer VIII Maus", "Lockheed SR-71 Blackbird", "X-15"],
        name => name switch { "Abrams" or "M1 Abrams" => "M1 Abrams", "Maus" => "Panzer VIII Maus", _ => null });

    private static Chunk Make(string id, string equipment, string text, string variant = "unknown") => new(id, equipment, variant, "Specs", text, "u", 1);

    private static FactClaim Claim(string value, string unit, string chunk, string? variant = null) => new(value, unit, variant, chunk);

    private static IReadOnlyList<string> Check(string text, params FactClaim[] claims) => Check(text, null, claims);

    private static IReadOnlyList<string> Check(string text, GraphicSpec? graphic, FactClaim[] claims) =>
        Guard.Check(new Scenario("THE TANK", "THAT FAILED", [new ScenarioScene(text, "m", graphic, [], claims)]), Chunks.Keys.ToHashSet());

    [Fact]
    public void Accepts_ExactValueAndUnit() => Assert.Empty(Check("The Maus weighed 188 tonnes.", Claim("188", "t", "maus")));

    [Fact]
    public void Accepts_NamesWithoutClaims() =>
        Assert.Empty(Check("The M1 Abrams, Leopard 2, T-34, M1A2 and 2A7V met the SR-71."));

    [Theory]
    [InlineData("It weighed 189 tonnes.", "189", "t", "maus")]
    [InlineData("It weighed 188 pounds.", "188", "lb", "maus")]
    [InlineData("It weighed 188 pounds.", "188", "t", "maus")]
    [InlineData("It weighed 188 tons.", "188", "t", "maus")]
    [InlineData("It weighed 188 tonnes.", "188", "t", "t34")]
    [InlineData("It weighed 188 tonnes.", "188", "t", "invented")]
    [InlineData("It weighed 18 tonnes.", "18", "t", "maus")]
    [InlineData("It flew 3 inches.", "3", "in", "air")]
    public void Rejects_InventedOrMismatchedFigures(string text, string value, string unit, string chunk) =>
        Assert.NotEmpty(Check(text, Claim(value, unit, chunk)));

    [Fact]
    public void Rejects_FigureWithoutClaim() => Assert.Contains("no claim", Assert.Single(Check("It weighed 188 tonnes.")));

    [Fact]
    public void Rejects_FragmentNotRetrieved()
    {
        var scenario = new Scenario("A", "B", [new ScenarioScene("188 tonnes", "m", null, [], [Claim("188", "t", "maus")])]);
        Assert.NotEmpty(Guard.Check(scenario, new HashSet<string>()));
    }

    [Theory]
    [InlineData("The M1A1 weighs 63 short tons.", "63", "ST", "abrams", "M1A1", true)]
    [InlineData("The M1A2 weighs 63 short tons.", "63", "ST", "abrams", "M1A2", false)]
    [InlineData("The Abrams weighs 63 short tons.", "63", "ST", "abrams", "M1A1", false)]
    [InlineData("The Abrams weighs 63 short tons.", "63", "ST", "abrams", null, false)]
    [InlineData("The M1A2 SEPv3 weighs 73.6 short tons.", "73.6", "ST", "abrams", "M1A2 SEPv3", true)]
    [InlineData("The T-34-85 weighed 32.4 tonnes.", "32.4", "t", "t34", "T-34-85", true)]
    [InlineData("The T-34 weighed 32.4 tonnes.", "32.4", "t", "t34", null, false)]
    [InlineData("The T-34 weighed 26.5 tonnes.", "26.5", "t", "t34", null, true)]
    [InlineData("The M16A2 weighs 7.5 pounds.", "7.5", "lb", "m16", "M16A2", true)]
    [InlineData("The M16A1 weighs 7.5 pounds.", "7.5", "lb", "m16", "M16A1", false)]
    [InlineData("The M109A7 weighs 78,000 pounds.", "78,000", "lb", "a7", "M109A7", true)]
    [InlineData("It weighs 78,000 pounds.", "78,000", "lb", "a7", null, false)]
    public void Variant_MustMatchAndBeVisible(string text, string value, string unit, string chunk, string? variant, bool ok) =>
        Assert.Equal(ok, Check(text, Claim(value, unit, chunk, variant)).Count == 0);

    [Theory]
    [InlineData("It weighed 67,500 pounds empty.", "67500", "lb", "sr71")]
    [InlineData("It flew at Mach 3.3.", "3.3", "Mach", "sr71")]
    [InlineData("It reached 4,520 miles per hour in 1967.", "4,520", "mph", "x15")]
    [InlineData("It reached Mach 6.7.", "6.7", "Mach", "x15")]
    [InlineData("It flew at Mach 3 in level flight.", "3", "Mach", "air")]
    [InlineData("Its radar cross-section is about 0.001 m2.", "0.001", "m2", "rcs")]
    [InlineData("That is 0.0108 square feet.", "0.0108", "sq ft", "rcs")]
    [InlineData("Armor was 9.8 inches.", "9.8", "in", "air")]
    [InlineData("The intake gave 54% of thrust.", "54", "%", "air")]
    public void Accepts_UnitsInFieldNamesAndSynonyms(string text, string value, string unit, string chunk) =>
        Assert.Empty(Check(text, Claim(value, unit, chunk), Claim("1967", "", "x15")));

    [Fact]
    public void Graphics_AreCheckedToo()
    {
        var compare = new GraphicSpec("compare", Title: "Mass", Unit: "t", Items: [new("Maus", "188"), new("T-34", "26.5")]);
        var good = new[] { Claim("188", "t", "maus"), Claim("26.5", "t", "t34") };
        Assert.Empty(Check("Compare them.", compare, good));
        Assert.NotEmpty(Check("Compare them.", compare with { Unit = "lb" }, good));
        Assert.NotEmpty(Check("Compare them.", compare with { Items = [new("Abrams", "188"), new("T-34", "26.5")] }, good));
        Assert.NotEmpty(Check("Compare them.", compare, [good[0]]));
    }

    [Fact]
    public void Decades_AreYearsNotSeconds()
    {
        Assert.Empty(Check("Its shape came from 1970s computers.", Claim("1970", "", "rcs")));
        Assert.NotEmpty(Check("Its shape came from 1960s computers.", Claim("1960", "", "rcs")));
    }

    [Fact]
    public void Hook_IsCheckedWithFirstScene()
    {
        var scenario = new Scenario("THE 200 TON TANK", "B", [new ScenarioScene("It failed.", "m", null, [], [])]);
        Assert.NotEmpty(Guard.Check(scenario, Chunks.Keys.ToHashSet()));
    }
}
