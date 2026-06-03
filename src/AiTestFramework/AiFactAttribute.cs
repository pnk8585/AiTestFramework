using Xunit;

namespace AiTestFramework;

/// <summary>
/// Simple marker attribute for AI-powered tests.
/// No description needed — the spec is passed directly to RunTest().
///
/// Usage: [AiFact]
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class AiFactAttribute : FactAttribute
{
}
