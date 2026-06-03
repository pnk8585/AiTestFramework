namespace AiTestFramework;

/// <summary>
/// The AI's verdict on a single test evaluation.
/// </summary>
public class AiTestResult
{
    /// <summary>Whether the test passed AI evaluation.</summary>
    public bool Passed { get; init; }

    /// <summary>Short pass/fail label, e.g. "PASS" or "FAIL".</summary>
    public string Verdict { get; init; } = "PASS";

    /// <summary>Human-readable explanation of the AI's reasoning.</summary>
    public string Explanation { get; init; } = "";

    /// <summary>The reason for failure (only when Passed is false).</summary>
    public string? FailureReason { get; init; }

    public static AiTestResult Pass(string explanation = "") =>
        new() { Passed = true, Verdict = "PASS", Explanation = explanation };

    public static AiTestResult Fail(string reason, string explanation = "") =>
        new() { Passed = false, Verdict = "FAIL", FailureReason = reason, Explanation = explanation };
}
