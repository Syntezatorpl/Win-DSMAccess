using DsmAccess.WinForms;

namespace DsmAccess.Tests.TestSupport;

/// <summary>The languages built into the program, for theories that check every language: a new language file is checked too.</summary>
public static class BuiltInLanguages
{
    public static TheoryData<string> Codes
    {
        get
        {
            var codes = new TheoryData<string>();
            foreach (var code in UiLanguages.BuiltInFiles().Keys.Order(StringComparer.Ordinal))
            {
                codes.Add(code);
            }

            return codes;
        }
    }
}
