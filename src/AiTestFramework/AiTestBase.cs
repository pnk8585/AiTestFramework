using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace AiTestFramework;

/// <summary>
/// Base class for AI-powered tests.
///
/// Tests use the unified RunTest() method which accepts EITHER:
///
///   (a) Inline instruction:
///       await RunTest("Test Calculator.Add with 2 and 3, should return 5");
///
///   (b) Path to a .md spec file:
///       await RunTest("specs/add-test.md");
///
/// The AI reads the instruction + class info → plans (method, args) →
/// framework executes via reflection → AI evaluates → PASS/FAIL.
///
/// Requires [AiSetup(typeof(YourClass), "...")] on the test class.
/// </summary>
public abstract class AiTestBase : IAsyncLifetime
{
    private string? _setupContext;
    private string? _additionalContext;
    private Type? _sutType;
    private readonly AiTestEngine _engine;

    protected AiTestBase(string? apiKey = null, string? model = null)
    {
        _engine = new AiTestEngine(apiKey, model);
        LoadSetupContext();
    }

    /// <summary>
    /// Provide additional context for the AI evaluation.
    /// Call this before RunTest() to add runtime info.
    /// </summary>
    protected void SetContext(string context)
    {
        _additionalContext = context;
    }

    // ── Unified RunTest ─────────────────────────────────────────────

    /// <summary>
    /// Run an AI-powered test using the given spec.
    ///
    /// If <paramref name="spec"/> ends with ".md", it is treated as a
    /// file path (relative to the project root) and the file contents
    /// are used as the instruction.
    ///
    /// Otherwise <paramref name="spec"/> is used directly as the
    /// natural-language test instruction.
    ///
    /// Flow: AI reads instruction + class info → AI plans (method, args)
    /// → framework executes via reflection → AI evaluates → PASS/FAIL.
    /// </summary>
    protected async Task RunTest(string spec, [CallerMemberName] string? callerMethodName = null)
    {
        if (_sutType == null)
        {
            throw new InvalidOperationException(
                "RunTest requires [AiSetup(typeof(YourClass), \"...\")] on the test class.");
        }

        var instruction = ResolveSpec(spec);

        var result = await _engine.AutoEvaluateAsync(
            instruction, _sutType,
            setupContext: _setupContext);

        if (!result.Passed)
            throw new AiTestFailedException(result.FailureReason ?? "Test failed", result.Explanation);
    }

    // ── Spec Resolution ─────────────────────────────────────────────

    /// <summary>
    /// Resolve the spec string. If it ends with ".md", read the file.
    /// Otherwise return the string as-is.
    ///
    /// Searches multiple locations in order:
    ///   1. As an absolute path
    ///   2. Relative to Environment.CurrentDirectory
    ///   3. Relative to AppContext.BaseDirectory (test bin directory)
    ///   4. Walking up from AppContext.BaseDirectory looking for the file
    ///      (handles the common case where specs/ lives in the project dir
    ///       but dotnet test runs from the bin/ output directory)
    /// </summary>
    private static string ResolveSpec(string spec)
    {
        if (!spec.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            return spec;

        // Priority-ordered list of base directories to try
        var candidates = new List<string>
        {
            spec, // absolute path
            Path.GetFullPath(spec), // relative to CWD
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, spec)),
        };

        // Walk up from AppContext.BaseDirectory to find the project root
        // (look for .csproj or .slnx files as markers)
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10; i++) // max 10 levels up
        {
            dir = Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(dir) || dir == Path.GetPathRoot(dir))
                break;
            candidates.Add(Path.GetFullPath(Path.Combine(dir, spec)));

            // Also try without the parent traversal if we hit a known project marker
            if (Directory.GetFiles(dir, "*.csproj").Length > 0 ||
                Directory.GetFiles(dir, "*.slnx").Length > 0)
            {
                // This is a good candidate for project root
                candidates.Add(Path.GetFullPath(Path.Combine(dir, spec)));
            }
        }

        foreach (var path in candidates.Distinct())
        {
            if (File.Exists(path))
                return File.ReadAllText(path);
        }

        throw new FileNotFoundException(
            $"Spec file not found: '{spec}'. Searched:\n" +
            string.Join("\n", candidates.Distinct().Select(p => $"  - {p}")));
    }

    // ── Setup ──────────────────────────────────────────────────────

    private void LoadSetupContext()
    {
        var setupAttr = GetType().GetCustomAttribute<AiSetupAttribute>(inherit: false);
        if (setupAttr != null)
        {
            _setupContext = setupAttr.SetupInstructions;
            _sutType = setupAttr.SystemUnderTest;
        }
    }

    public virtual Task InitializeAsync() => Task.CompletedTask;
    public virtual Task DisposeAsync() => Task.CompletedTask;
}
