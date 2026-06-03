using AiTestFramework;
using AiTestFramework.Sample.Classes;

namespace AiTestFrameworkSample;

/// <summary>
/// AI-powered Calculator tests using the unified RunTest() pattern.
///
/// Each test uses [AiFact] as a simple marker and passes the
/// instruction to RunTest() — either as inline text or as a
/// path to a .md spec file.
///
/// Requires [AiSetup(typeof(Calculator), "...")] so the AI knows
/// which class to reflect on.
/// </summary>
[AiSetup(typeof(Calculator),
    "Calculator class with Add(int,int), Subtract(int,int), Multiply(int,int), Divide(int,int). All return int.")]
public class CalculatorAiTests : AiTestBase
{
    // ── Inline spec ─────────────────────────────────────────────────

    [AiFact]
    public async Task Add_Manual()
    {
        await RunTest("Test Calculator.Add with 2 and 3, should return 5");
    }

    [AiFact]
    public async Task Subtract_Manual()
    {
        await RunTest("Test Calculator.Subtract with 20 and 10, should return 10");
    }

    // ── File-based spec (.md) ──────────────────────────────────────

    [AiFact]
    public async Task Add_FromSpec()
    {
        await RunTest("specs/add-test.md");
    }

    [AiFact]
    public async Task Multiply_FromSpec()
    {
        await RunTest("specs/multiply-test.md");
    }

    [AiFact]
    public async Task Divide_FromSpec()
    {
        await RunTest("specs/divide-test.md");
    }

    // ── Deliberate fail ────────────────────────────────────────────

    [AiFact]
    public async Task Add_Fail()
    {
        await RunTest("Test Calculator.Add with 1 and 1. Verify the result is 3 (this should FAIL).");
    }
}
