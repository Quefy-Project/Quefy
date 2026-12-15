namespace Quefy.Api.Infrastructure;

/// <summary>
/// Loads the nearest <c>.env</c> (current directory or app directory, walking up to the repo root) into the
/// process environment so hosts can keep keys like <c>OPENROUTER_API_KEY</c> in one gitignored file.
/// Variables that are already set win; values are never logged.
/// </summary>
public static class DotEnv
{
    public static string? Load()
    {
        var file = Find(Directory.GetCurrentDirectory()) ?? Find(AppContext.BaseDirectory);
        if (file is null)
        {
            return null;
        }

        foreach (var (key, value) in Parse(File.ReadAllLines(file)))
        {
            if (Environment.GetEnvironmentVariable(key) is null)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }

        return file;
    }

    public static IEnumerable<(string Key, string Value)> Parse(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line[7..].TrimStart();
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
            {
                value = value[1..^1];
            }
            else if (value.IndexOf(" #", StringComparison.Ordinal) is var comment and >= 0)
            {
                value = value[..comment].TrimEnd();
            }

            yield return (key, value);
        }
    }

    private static string? Find(string start)
    {
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            // Stop at the repository (or solution) root.
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return null;
            }
        }

        return null;
    }
}
