using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiTestFramework;

/// <summary>
/// Calls OpenAI to evaluate whether a test result matches the natural language description.
/// Configure via OPENAI_API_KEY env var (or pass key to constructor).
/// </summary>
public class AiTestEngine
{
    private static readonly HttpClient _http = new();
    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private readonly string _apiKey;
    private readonly string _model;

    private struct OpenAiChoice
    {
        public OpenAiMessage? message { get; set; }
    }

    private struct OpenAiMessage
    {
        public string? content { get; set; }
    }

    private struct OpenAiBody
    {
        public OpenAiChoice[]? choices { get; set; }
    }

    private struct AiPlan
    {
        [JsonPropertyName("methodName")]
        public string methodName { get; set; }
        [JsonPropertyName("arguments")]
        public JsonElement? arguments { get; set; }
        [JsonPropertyName("comparisonRule")]
        public string? comparisonRule { get; set; }
    }

    private struct AiVerdict
    {
        public string verdict { get; set; }
        public string reason { get; set; }
        public string? explanation { get; set; }
    }

    public class ExecutionPlan
    {
        public string MethodName { get; init; } = "";
        public object?[] Arguments { get; init; } = [];
        public Type?[]? ArgTypes { get; init; }
    }

    public AiTestEngine(string? apiKey = null, string? model = null)
    {
        _apiKey = apiKey
                  ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY")
                  ?? throw new InvalidOperationException(
                      "OpenAI API key not found. Set OPENAI_API_KEY environment variable or pass it to the constructor.");
        _model = model ?? Environment.GetEnvironmentVariable("AITEST_MODEL") ?? "gpt-4o-mini";
    }

    // ──────────────────────────────────────────────────────────────────
    // Mode 1: Developer supplies the result, AI evaluates
    // ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Standard path: developer calls Verify(result) — AI checks result against description.
    /// </summary>
    public async Task<AiTestResult> EvaluateAsync(
        string description,
        object? actualResult,
        string? setupContext = null,
        string? additionalContext = null,
        CancellationToken ct = default)
    {
        var prompt = BuildEvalPrompt(description, actualResult, setupContext, additionalContext);
        var content = await CallOpenAiAsync(prompt, ct);
        return content == null
            ? AiTestResult.Fail("AI evaluation error", "OpenAI returned an empty response")
            : ParseVerdict(content);
    }

    // ──────────────────────────────────────────────────────────────────
    // Mode 2: AI plans, framework executes via reflection, AI evaluates
    // ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Auto path: test body is EMPTY. AI decides what method to call, with what args,
    /// framework executes via reflection, then AI evaluates the result.
    /// </summary>
    public async Task<AiTestResult> AutoEvaluateAsync(
        string description,
        Type sutType,
        string? setupContext = null,
        object? instanceOverride = null,
        CancellationToken ct = default)
    {
        // Step 1 — AI plans: which method, what args
        var planPrompt = BuildPlanPrompt(sutType, description, setupContext);
        var planContent = await CallOpenAiAsync(planPrompt, ct);
        if (planContent == null)
            return AiTestResult.Fail("AI evaluation error", "AI did not return a test plan");

        var plan = ParseExecutionPlan(planContent, sutType);
        if (plan == null)
            return AiTestResult.Fail("AI evaluation error",
                $"AI returned an unparseable plan: {Truncate(planContent, 300)}");

        // Step 2 — Execute via reflection
        object? actualResult;
        string executionDetail;

        try
        {
            var instance = instanceOverride ?? Activator.CreateInstance(sutType);
            var paramTypes = plan.Arguments.Select(a => a?.GetType() ?? typeof(object)).ToArray();
            var method = sutType.GetMethod(plan.MethodName, paramTypes);

            if (method == null)
                return AiTestResult.Fail("Test execution error",
                    $"Method '{plan.MethodName}' with matching params not found on {sutType.Name}. " +
                    $"Available: {string.Join(", ", sutType.GetMethods(BindingFlags.Public | BindingFlags.Instance).Select(m => $"{m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})"))}");

            actualResult = method.Invoke(instance, plan.Arguments);
            executionDetail = $"Called {sutType.Name}.{plan.MethodName}({string.Join(", ", plan.Arguments)}) → {actualResult ?? "null"}";
        }
        catch (Exception ex)
        {
            // Unwrap TargetInvocationException to get the real error
            var real = ex.InnerException?.Message ?? ex.Message;
            return AiTestResult.Fail("Test execution error",
                $"Failed to invoke {sutType.Name}.{plan.MethodName}: {real}");
        }

        // Step 3 — AI evaluates the result
        return await EvaluateAsync(description, actualResult, setupContext,
            additionalContext: executionDetail, ct: ct);
    }

    // ──────────────────────────────────────────────────────────────────
    // OpenAI call
    // ──────────────────────────────────────────────────────────────────

    private async Task<string?> CallOpenAiAsync(string prompt, CancellationToken ct)
    {
        var requestBody = new
        {
            model = _model,
            messages = new[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = prompt },
            },
            temperature = 0.0,
            response_format = new { type = "json_object" },
        };

        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions")
        {
            Content = JsonContent.Create(requestBody, options: _json),
        };
        request.Headers.Authorization = new("Bearer", _apiKey);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new
            {
                verdict = "FAIL",
                reason = "AI evaluation error",
                explanation = $"OpenAI API call failed: {ex.Message}"
            });
        }

        var body = await response.Content.ReadFromJsonAsync<OpenAiBody?>(_json, ct);
        if (body?.choices is { Length: > 0 } choices)
            return choices[0].message?.content;
        return null;
    }

    // ──────────────────────────────────────────────────────────────────
    // Prompt builders
    // ──────────────────────────────────────────────────────────────────

    private static string BuildEvalPrompt(
        string description, object? actualResult,
        string? setupContext, string? additionalContext)
    {
        var resultStr = actualResult switch
        {
            null => "(no result was captured)",
            string s => s,
            _ => JsonSerializer.Serialize(actualResult, _json),
        };

        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(setupContext))
        {
            parts.Add("## Context About the Code Under Test");
            parts.Add(setupContext);
            parts.Add("");
        }

        parts.Add("## Test Description (Natural Language Spec)");
        parts.Add(description);
        parts.Add("");

        if (!string.IsNullOrWhiteSpace(additionalContext))
        {
            parts.Add("## Execution Context");
            parts.Add(additionalContext);
            parts.Add("");
        }

        parts.Add("## Actual Result Captured");
        parts.Add(resultStr);
        parts.Add("");
        parts.Add("## Your Task");
        parts.Add("Does the actual result match the test description?");
        parts.Add("Respond with a JSON object:");
        parts.Add("  - \"verdict\": \"PASS\" or \"FAIL\"");
        parts.Add("  - \"reason\": concise explanation");
        parts.Add("  - \"explanation\": optional detailed analysis");

        return string.Join("\n", parts);
    }

    private static string BuildPlanPrompt(Type sutType, string description, string? setupContext)
    {
        // Introspect the type for AI
        var methods = sutType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Where(m => !m.IsSpecialName) // skip property getters/setters
            .Select(m =>
            {
                var pars = string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                return $"  - {m.ReturnType.Name} {m.Name}({pars})";
            });

        var typeInfo = $"Type: {sutType.FullName}\nConstructors: {string.Join(", ", sutType.GetConstructors().Select(c => $"({string.Join(", ", c.GetParameters().Select(p => p.ParameterType.Name))})"))}\nMethods:\n{string.Join("\n", methods)}";

        var parts = new List<string>
        {
            "## Class Under Test",
            typeInfo,
            "",
        };

        if (!string.IsNullOrWhiteSpace(setupContext))
        {
            parts.Add("## Additional Context");
            parts.Add(setupContext);
            parts.Add("");
        }

        parts.Add("## Test Description");
        parts.Add(description);
        parts.Add("");
        parts.Add("## Your Task");
        parts.Add("Based on the type info and test description, decide what to test.");
        parts.Add("Return a JSON object with:");
        parts.Add("  - \"methodName\": the exact method name to call");
        parts.Add("  - \"arguments\": array of argument values (use integers, strings, booleans, or null)");
        parts.Add("  - \"comparisonRule\": \"exact\" (default, compare result against expected), \"ai\" (AI will evaluate the result)");
        parts.Add("");
        parts.Add("IMPORTANT: Only return methods and arguments that actually exist on the type.");
        parts.Add("Use constructor parameters that exist. The framework will instantiate the class.");

        return string.Join("\n", parts);
    }

    // ──────────────────────────────────────────────────────────────────
    // Response parsers
    // ──────────────────────────────────────────────────────────────────

    private static AiTestResult ParseVerdict(string content)
    {
        AiVerdict verdict;
        try
        {
            verdict = JsonSerializer.Deserialize<AiVerdict>(content, _json);
        }
        catch
        {
            return AiTestResult.Fail("AI evaluation error",
                $"Could not parse AI response: {Truncate(content, 500)}");
        }

        if (verdict.verdict?.Trim().ToUpperInvariant() == "PASS")
            return AiTestResult.Pass(verdict.explanation ?? verdict.reason);

        return AiTestResult.Fail(
            verdict.reason ?? "Test failed according to AI evaluation",
            verdict.explanation ?? "");
    }

    private static ExecutionPlan? ParseExecutionPlan(string content, Type sutType)
    {
        AiPlan plan;
        try
        {
            plan = JsonSerializer.Deserialize<AiPlan>(content, _json);
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(plan.methodName))
            return null;

        var args = new List<object?>();
        if (plan.arguments.HasValue)
        {
            foreach (var el in plan.arguments.Value.EnumerateArray())
            {
                args.Add(el.ValueKind switch
                {
                    JsonValueKind.Number => el.TryGetInt32(out var i) ? i : (object)el.GetDouble(),
                    JsonValueKind.String => el.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Null => null,
                    _ => el.GetRawText(),
                });
            }
        }

        return new ExecutionPlan
        {
            MethodName = plan.methodName,
            Arguments = args.ToArray(),
        };
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";

    private const string SystemPrompt = """
        You are an expert QA automation engine. Your job is to evaluate whether
        the actual result of executing code matches a natural language test description.
        Be precise but fair. Return ONLY valid JSON. No markdown, no extra text, no code fences.
        """;
}
