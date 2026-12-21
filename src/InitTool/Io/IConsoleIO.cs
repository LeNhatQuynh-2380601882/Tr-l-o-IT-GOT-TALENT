namespace InitTool.Io;

/// <summary>Vao/ra voi nguoi dung; tach thanh interface de test bang kich ban.</summary>
public interface IConsoleIO
{
    string Ask(string question, string? defaultValue = null);
    int Choose(string question, IReadOnlyList<string> options);
    /// <summary>True chi khi nguoi dung go dung chu CO.</summary>
    bool ConfirmCo(string question);
    void Info(string text);
    void Warn(string text);
}
