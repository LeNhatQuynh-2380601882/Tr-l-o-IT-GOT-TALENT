using InitTool.Plan;

namespace InitTool.Tests;

public class DiffPrinterTests
{
    private const string Key = "SECRETKEY0123456789SECRETKEY0123456789SECRETKE";

    [Fact]
    public void Modified_file_prints_unified_hunk_with_context_only()
    {
        var old = string.Join("\n", Enumerable.Range(1, 40).Select(i => "dong " + i)) + "\n";
        var neu = old.Replace("dong 20\n", "dong 20\nDONG MOI\n");
        var io = new ScriptedConsoleIO();
        DiffPrinter.Print(new ChangeSet(new[] { new FileChange("a.txt", old, neu, false) }, Array.Empty<string>(), Key), io);

        var text = string.Join("\n", io.Output);
        Assert.Contains("--- a/a.txt", text);
        Assert.Contains("+++ b/a.txt", text);
        Assert.Contains("@@", text);
        Assert.Contains("+DONG MOI", io.Output);
        Assert.Contains(" dong 20", io.Output);
        Assert.DoesNotContain(" dong 1", io.Output);   // xa vung thay doi: khong in
        Assert.DoesNotContain(" dong 40", io.Output);
        Assert.Empty(io.Warnings);
    }

    [Fact]
    public void New_file_prints_all_lines_as_added()
    {
        var io = new ScriptedConsoleIO();
        DiffPrinter.Print(new ChangeSet(new[] { new FileChange("n.txt", null, "a\nb\n", false) }, Array.Empty<string>(), Key), io);
        Assert.Contains("--- /dev/null", io.Output);
        Assert.Contains("+++ b/n.txt", io.Output);
        Assert.Contains("+a", io.Output);
        Assert.Contains("+b", io.Output);
    }

    [Fact]
    public void Site_key_is_masked_everywhere()
    {
        var io = new ScriptedConsoleIO();
        var cs = new ChangeSet(new[] { new FileChange(".env.tro-ly-ai", null, $"TRO_LY_AI_KEY={Key}\n", false) }, Array.Empty<string>(), Key);
        DiffPrinter.Print(cs, io);
        Assert.DoesNotContain(io.Output, l => l.Contains(Key));
        Assert.Contains(io.Output, l => l.Contains("TRO_LY_AI_KEY=") && l.Contains("****"));
    }

    [Fact]
    public void Ai_written_file_gets_warning_before_its_diff()
    {
        var io = new ScriptedConsoleIO();
        var cs = new ChangeSet(new[]
        {
            new FileChange("ok.php", null, "x\n", false),
            new FileChange("ai_token.go", null, "package main\n", true),
        }, Array.Empty<string>(), Key);
        DiffPrinter.Print(cs, io);

        // AI chi de xuat bieu thuc/duong dan (khong bao gio viet code endpoint): canh bao noi dung ro dieu do
        Assert.Equal(new[] { "NOI DUNG CO BIEU THUC/DUONG DAN DO AI DE XUAT, CAN KIEM TRA: ai_token.go" }, io.Warnings);
        var warnAt = io.Output.IndexOf("NOI DUNG CO BIEU THUC/DUONG DAN DO AI DE XUAT, CAN KIEM TRA: ai_token.go");
        var diffAt = io.Output.FindIndex(l => l.StartsWith("+++ b/ai_token.go"));
        Assert.True(warnAt >= 0 && warnAt < diffAt);
        Assert.Contains(io.Output, l => l.StartsWith("+++ b/ai_token.go") && l.Contains("[AI de xuat"));
    }

    [Fact]
    public void Unchanged_file_prints_no_hunk()
    {
        var io = new ScriptedConsoleIO();
        DiffPrinter.Print(new ChangeSet(new[] { new FileChange("s.txt", "same\n", "same\n", false) }, Array.Empty<string>(), Key), io);
        Assert.DoesNotContain(io.Output, l => l.StartsWith("@@"));
    }

    [Fact]
    public void Huge_rewrite_falls_back_without_blowing_up()
    {
        var a = string.Join("\n", Enumerable.Range(0, 6000).Select(i => "a" + i));
        var b = string.Join("\n", Enumerable.Range(0, 6000).Select(i => "b" + i));
        var io = new ScriptedConsoleIO();
        DiffPrinter.Print(new ChangeSet(new[] { new FileChange("big.txt", a, b, false) }, Array.Empty<string>(), Key), io);
        Assert.Contains("-a0", io.Output);
        Assert.Contains("+b5999", io.Output);
    }
}
