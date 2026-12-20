using System.Text;
using InitTool.Ai;
using InitTool.Env;

namespace InitTool.Tests;

public class EnvFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("envtest").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string content)
    {
        var path = Path.Combine(_dir, ".env");
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(content));
        return path;
    }

    [Fact]
    public void EnvFile_preserves_crlf_comments_and_appends_missing_key()
    {
        var path = Write("# Cau hinh he thong - tieng Viet co dau\r\nDB_PASSWORD=abc\r\n\r\nALLOWED_ORIGINS=http://a\r\n");
        var env = EnvFile.Load(path);

        env.Set("AI_MODEL", "llama3");
        env.Set("DB_PASSWORD", "xyz");
        env.Save();

        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal(
            "# Cau hinh he thong - tieng Viet co dau\r\nDB_PASSWORD=xyz\r\n\r\nALLOWED_ORIGINS=http://a\r\nAI_MODEL=llama3\r\n",
            new UTF8Encoding(false).GetString(bytes));
        Assert.Equal("xyz", EnvFile.Load(path).Get("DB_PASSWORD"));
        Assert.Null(EnvFile.Load(path).Get("KHONG_CO"));
    }

    [Fact]
    public void EnvFile_keeps_lf_and_unchanged_file_is_not_rewritten()
    {
        var path = Write("A=1\n# ghi chu\nB=2\n");
        var env = EnvFile.Load(path);
        env.Set("A", "1");
        env.Save();
        Assert.Equal("A=1\n# ghi chu\nB=2\n", File.ReadAllText(path));

        env.Set("C", "3");
        env.Save();
        Assert.Equal("A=1\n# ghi chu\nB=2\nC=3\n", File.ReadAllText(path));
    }

    [Fact]
    public void EnvFile_missing_file_is_created_with_key()
    {
        var path = Path.Combine(_dir, "moi.env");
        var env = EnvFile.Load(path);
        env.Set("X", "y");
        env.Save();
        Assert.Equal("X=y\n", File.ReadAllText(path));
    }

    [Fact]
    public void EnvFile_commented_key_is_not_matched()
    {
        var path = Write("# AI_MODEL=old\n");
        var env = EnvFile.Load(path);
        Assert.Null(env.Get("AI_MODEL"));
        env.Set("AI_MODEL", "new");
        env.Save();
        Assert.Equal("# AI_MODEL=old\nAI_MODEL=new\n", File.ReadAllText(path));
    }

    [Fact]
    public void EnvFile_list_add_remove()
    {
        var path = Write("ALLOWED_ORIGINS=http://a\r\n");
        var env = EnvFile.Load(path);

        env.AddToList("ALLOWED_ORIGINS", "http://b");
        Assert.Equal("http://a,http://b", env.Get("ALLOWED_ORIGINS"));
        env.AddToList("ALLOWED_ORIGINS", "http://b");
        Assert.Equal("http://a,http://b", env.Get("ALLOWED_ORIGINS"));

        env.RemoveFromList("ALLOWED_ORIGINS", "http://a");
        Assert.Equal("http://b", env.Get("ALLOWED_ORIGINS"));

        env.AddToList("JWT_SITE_KEYS", "ma1:khoa1");
        env.AddToList("JWT_SITE_KEYS", "ma2:khoa2");
        env.RemoveFromListByPrefix("JWT_SITE_KEYS", "ma1:");
        Assert.Equal("ma2:khoa2", env.Get("JWT_SITE_KEYS"));

        env.RemoveFromList("KHONG_CO", "x"); // khong tao khoa moi
        env.Save();
        Assert.Equal("ALLOWED_ORIGINS=http://b\r\nJWT_SITE_KEYS=ma2:khoa2\r\n", File.ReadAllText(path));
    }

    [Fact]
    public void AiSettings_legacy_gemini()
    {
        var env = EnvFile.Load(Write("GEMINI_API_KEY=k\nGEMINI_MODEL=m\n"));
        var s = AiSettings.FromEnv(env);

        Assert.NotNull(s);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/openai/", s!.BaseUrl);
        Assert.Equal("m", s.Model);
        Assert.Equal("k", s.ApiKey);
        Assert.Equal("Google Gemini", s.ProviderName);
    }

    [Fact]
    public void AiSettings_legacy_gemini_default_model_and_none()
    {
        Assert.Equal("gemini-2.5-flash", AiSettings.FromEnv(EnvFile.Load(Write("GEMINI_API_KEY=k\nGEMINI_MODEL=\n")))!.Model);
        Assert.Null(AiSettings.FromEnv(EnvFile.Load(Write("OTHER=1\n"))));
    }

    [Fact]
    public void AiSettings_ai_vars_win_and_ollama_host_becomes_localhost()
    {
        var s = AiSettings.FromEnv(EnvFile.Load(Write(
            "GEMINI_API_KEY=k\nAI_BASE_URL=http://host.docker.internal:11434/v1\nAI_MODEL=llama3\nAI_API_KEY=\n")))!;
        Assert.Equal("http://localhost:11434/v1", s.BaseUrl);
        Assert.Equal("llama3", s.Model);
        Assert.Null(s.ApiKey);
        Assert.Equal("Ollama (chạy trên máy)", s.ProviderName);
    }

    [Theory]
    [InlineData("https://api.groq.com/openai/v1", "Groq")]
    [InlineData("https://openrouter.ai/api/v1", "OpenRouter")]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai/", "Google Gemini")]
    [InlineData("https://api.example.org/v1", "api.example.org")]
    public void AiSettings_provider_names(string url, string expected)
    {
        var s = AiSettings.FromEnv(EnvFile.Load(Write($"AI_BASE_URL={url}\nAI_MODEL=m\nAI_API_KEY=k\n")))!;
        Assert.Equal(expected, s.ProviderName);
    }
}
