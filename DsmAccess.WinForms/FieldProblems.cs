namespace DsmAccess.WinForms;

/// <summary>
/// How a form with its own layout (not a <see cref="FieldsDialog"/>) reports what is wrong with it: one
/// text for the message and for a focusable error summary, a message the user must dismiss, and then the focus on the first faulty control with
/// every typed value left alone. <see cref="FieldsDialog"/> builds its text with the same <see cref="Text"/>.
/// </summary>
internal static class FieldProblems
{
    /// <summary>The text of a set of problems: the sentence itself for one, a heading and one "field: sentence" line each for several.</summary>
    public static string Text(IReadOnlyList<FieldProblem> problems, Func<string, string> nameOf)
    {
        if (problems.Count == 1)
        {
            return problems[0].Message;
        }

        var lines = problems.Select(p => "- " + Strings.FieldProblemLine(nameOf(p.Key), p.Message));
        return Strings.FormProblemsHeading(problems.Count) + Environment.NewLine + string.Join(Environment.NewLine, lines);
    }

    /// <summary>The name a problem line gives a control: its accessible name, else its text without the mnemonic, else the key.</summary>
    public static string NameOf(Control? control, string key) =>
        control is null ? key : !string.IsNullOrWhiteSpace(control.AccessibleName) ? control.AccessibleName! : Strings.Plain(control.Text).Trim().TrimEnd(':') is { Length: > 0 } text ? text : key;

    /// <summary>
    /// Shows the problems: the summary box (when the form has one) gets the text, the message is shown and, once it is dismissed, the first
    /// problem's control receives the focus. Returns false so a caller can <c>return Report(...)</c> from its accept handler.
    /// </summary>
    public static bool Report(
        Form form, IFormPrompts prompts, IReadOnlyList<FieldProblem> problems, Func<string, Control?> find, TextBox? summary = null, Label? summaryLabel = null, Action? changed = null)
    {
        if (problems.Count == 0)
        {
            return true;
        }

        var text = Text(problems, key => NameOf(find(key), key));
        if (summary is not null)
        {
            summary.Text = text;
            summary.Visible = true;
            if (summaryLabel is not null)
            {
                summaryLabel.Visible = true;
            }

            changed?.Invoke();
        }

        prompts.Warn(form, form.Text, text, error: false);
        if (find(problems[0].Key) is { } first)
        {
            for (var parent = first.Parent; parent is not null; parent = parent.Parent)
            {
                if (parent is ScrollableControl { AutoScroll: true } scrollable)
                {
                    scrollable.ScrollControlIntoView(first);
                    break;
                }
            }

            first.Focus();
            form.ActiveControl = first;
            if (first is TextBox { ReadOnly: false } box)
            {
                box.Select(box.TextLength, 0);
            }
        }

        return false;
    }

    /// <summary>Hides the summary (the form is valid again).</summary>
    public static void Clear(TextBox? summary, Label? summaryLabel, Action? changed = null)
    {
        if (summary is null)
        {
            return;
        }

        summary.Text = string.Empty;
        summary.Visible = false;
        if (summaryLabel is not null)
        {
            summaryLabel.Visible = false;
        }

        changed?.Invoke();
    }
}
