using InitTool.Io;

namespace InitTool.Tests;

/// <summary>Nguoi dung gia lap: tra loi theo kich ban, ghi lai moi thong bao.</summary>
public sealed class ScriptedConsoleIO(bool confirmCo = true) : IConsoleIO
{
    public List<string> Output { get; } = new();
    public int ConfirmCalls { get; private set; }
    public List<string> Questions { get; } = new();

    public string Ask(string question, string? defaultValue = null) => defaultValue ?? "";
    public int Choose(string question, IReadOnlyList<string> options) => 0;
    public bool ConfirmCo(string question) { ConfirmCalls++; Questions.Add(question); return confirmCo; }
    public void Info(string text) => Output.Add(text);
    public void Warn(string text) => Output.Add(text);
}
