namespace AiTestFramework;

/// <summary>
/// Thrown when an AI-evaluated test fails. xUnit treats this as a test failure.
/// </summary>
public class AiTestFailedException : Exception
{
    public string? AiExplanation { get; }

    public AiTestFailedException(string failureReason, string? explanation = null)
        : base(failureReason)
    {
        AiExplanation = explanation;
    }
}
