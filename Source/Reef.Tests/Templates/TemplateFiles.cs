namespace Reef.Tests.Templates;

public static class TemplateFiles
{
    public static string FindTemplatesDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Templates");
            if (File.Exists(Path.Combine(candidate, "Email_-_Generic_Transactional.ScribanTemplate.html")))
                return candidate;
        }
        throw new DirectoryNotFoundException("Templates folder not found above the test output folder");
    }
}
