namespace DsmAccess.WinForms;

/// <summary>
/// The text box of every read-only text a user may review (status, messages, details, warnings). It is read-only and a tab stop,
/// and while it is read-only the focus never selects its text.
/// <para>
/// A WinForms <see cref="TextBox"/> selects all of its text on the first focus after its text was set, unless the program set a selection itself
/// (measured on the .NET runtime: assigning <see cref="Control.Text"/> clears that flag, <see cref="TextBoxBase.Select(int, int)"/> sets it). NVDA
/// then read the text twice: once as the window's text or the field's value, and again as the new selection ("zaznaczone" and the whole text;
/// the HTTP warning, the package questions, "O programie"); a later change of the text was heard only as "selection
/// removed". The selection the box already has is kept as it is, so the caret stays where the user left it.
/// </para>
/// </summary>
internal sealed class ReadOnlyTextBox : TextBox
{
    public ReadOnlyTextBox()
    {
        ReadOnly = true;
        TabStop = true;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        if (ReadOnly && SelectionLength == 0)
        {
            // A set selection: TextBox.OnGotFocus selects all only while no selection was set since the text changed.
            Select(SelectionStart, 0);
        }

        base.OnGotFocus(e);
    }
}
