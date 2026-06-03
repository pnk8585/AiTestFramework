namespace AiTestFramework;

/// <summary>
/// Decorates a test class with setup instructions in natural language.
/// The AI reads these before evaluating any tests in the class.
/// Optionally specify the Type under test so the framework can reflect on it.
/// 
/// Usage: [AiSetup("Calculator has Add(int,int) returning sum")]
///        [AiSetup(typeof(Calculator), "Has Add, Subtract, Multiply, Divide")]
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public class AiSetupAttribute : Attribute
{
    /// <summary>Natural language setup/context about the class under test.</summary>
    public string SetupInstructions { get; }

    /// <summary>
    /// The Type of the class under test. When set, the framework can use
    /// reflection to discover methods, invoke them, and evaluate results.
    /// </summary>
    public Type? SystemUnderTest { get; }

    public AiSetupAttribute(string setupInstructions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(setupInstructions);
        SetupInstructions = setupInstructions;
    }

    public AiSetupAttribute(Type systemUnderTest, string setupInstructions)
    {
        ArgumentNullException.ThrowIfNull(systemUnderTest);
        ArgumentException.ThrowIfNullOrWhiteSpace(setupInstructions);
        SystemUnderTest = systemUnderTest;
        SetupInstructions = setupInstructions;
    }
}
