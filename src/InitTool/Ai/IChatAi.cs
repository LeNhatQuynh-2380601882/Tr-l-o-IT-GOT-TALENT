namespace InitTool.Ai;

public interface IChatAi
{
    /// <summary>Gui prompt, tra ve noi dung tra loi (mong doi la JSON); null khi loi/het han cho.</summary>
    Task<string?> CompleteJsonAsync(string system, string user, CancellationToken ct);
}
