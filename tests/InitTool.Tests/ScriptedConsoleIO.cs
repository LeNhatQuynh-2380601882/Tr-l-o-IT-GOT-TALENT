using InitTool.Io;

namespace InitTool.Tests;

/// <summary>
/// Nguoi dung gia lap: tra loi theo kich ban, ghi lai moi thong bao.
/// Answer(...) / Pick(...) xep hang cau tra loi cho Ask / Choose; het kich ban thi Ask tra gia tri mac dinh, Choose tra 0.
/// </summary>
public sealed class ScriptedConsoleIO(bool confirmCo = true) : IConsoleIO
{
    private readonly Queue<string> _answers = new();
    private readonly Queue<int> _picks = new();

    public List<string> Output { get; } = new();
    public List<string> Warnings { get; } = new();
    public int ConfirmCalls { get; private set; }
    public List<string> Questions { get; } = new();
    /// <summary>Moi lan Ask: cau hoi + gia tri mac dinh duoc de xuat.</summary>
    public List<(string Question, string? Default)> Asked { get; } = new();
    public List<string> ChooseQuestions { get; } = new();
    public List<string> ChooseOptions { get; } = new();

    public ScriptedConsoleIO Answer(params string[] answers) { foreach (var a in answers) _answers.Enqueue(a); return this; }
    public ScriptedConsoleIO Pick(params int[] picks) { foreach (var p in picks) _picks.Enqueue(p); return this; }

    public string Ask(string question, string? defaultValue = null)
    {
        Asked.Add((question, defaultValue));
        if (_answers.Count == 0) return defaultValue ?? "";
        var answer = _answers.Dequeue();
        return string.IsNullOrWhiteSpace(answer) ? defaultValue ?? "" : answer;
    }

    public int Choose(string question, IReadOnlyList<string> options)
    {
        ChooseQuestions.Add(question);
        ChooseOptions.AddRange(options);
        return _picks.Count == 0 ? 0 : _picks.Dequeue();
    }

    public bool ConfirmCo(string question) { ConfirmCalls++; Questions.Add(question); return confirmCo; }
    public void Info(string text) => Output.Add(text);
    public void Warn(string text) { Output.Add(text); Warnings.Add(text); }
}
