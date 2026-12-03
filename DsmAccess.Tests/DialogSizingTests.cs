using System.Drawing;
using System.Windows.Forms;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The sizing rule of dialogs. Windows are measured on forms that have a handle but are never shown.
/// The display scale is emulated by working areas: a monitor of 3840 x 2160 pixels at 300% offers a program that lays out in 96-DPI pixels the
/// same room as a 1280 x 720 monitor at 100%, so the same content is tested against the logical equivalents of the real monitors. What a real
/// 200% or 300% monitor, a high-contrast theme and other system fonts do is not covered by these tests.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class DialogSizingTests
{
    /// <summary>Working areas (taskbar subtracted) as a 96-DPI program sees them: name, real width and height in pixels, scale in percent.</summary>
    public static TheoryData<string, int, int, int> Monitors => new()
    {
        { "1920x1080 at 100%", 1920, 1040, 100 },
        { "1366x768 at 100%", 1366, 728, 100 },
        { "1280x720 at 100%", 1280, 680, 100 },
        { "1920x1080 at 200%", 1920, 1040, 200 },
        { "3840x2160 at 200%", 3840, 2120, 200 },
        { "1920x1080 at 300%", 1920, 1040, 300 },
        { "3840x2160 at 300%", 3840, 2120, 300 },
        { "1024x768 at 100%", 1024, 728, 100 },
    };

    private static Rectangle AreaOf(int width, int height, int percent) => new(0, 0, width * 100 / percent, height * 100 / percent);

    private static void InLanguage(string code, Action work) => NavigationRig.InLanguage(code, work);

    private static string Long(string unit, int times) => string.Join(" ", Enumerable.Repeat(unit, times));

    private static void AssertInside(Control child, Control within, string what)
    {
        var bounds = within.RectangleToClient(child.Parent!.RectangleToScreen(child.Bounds));
        Assert.True(within.ClientRectangle.Contains(bounds), $"{what}: {bounds} is not inside {within.ClientRectangle}");
    }

    // ------------------------------------------------------------ the pure rule

    [Theory]
    [InlineData(500, 300, 20, 30, 1280, 720, 500, 300)]       // fits: unchanged
    [InlineData(2000, 1500, 20, 30, 1280, 720, 1260, 690)]    // too big: limited with the frame included
    [InlineData(2000, 300, 20, 30, 1280, 720, 1260, 300)]     // only the width is limited
    [InlineData(500, 2000, 20, 30, 640, 400, 500, 370)]       // only the height is limited
    [InlineData(0, 0, 20, 30, 1280, 720, 1, 1)]               // never below one pixel
    public void A_window_asks_for_its_content_but_never_for_more_than_the_working_area_minus_its_frame(int wantedW, int wantedH, int frameW, int frameH, int areaW, int areaH, int expectedW, int expectedH)
    {
        var fitted = DialogSizing.Fit(new Size(wantedW, wantedH), new Size(frameW, frameH), new Rectangle(0, 0, areaW, areaH));

        Assert.Equal(new Size(expectedW, expectedH), fitted);
        Assert.True(fitted.Width + frameW <= areaW || fitted.Width == 1);
    }

    [Theory]
    [InlineData(96, 980, 700)]
    [InlineData(120, 1225, 875)]
    [InlineData(144, 1470, 1050)]
    [InlineData(192, 1960, 1400)]
    [InlineData(288, 2940, 2100)]
    public void A_design_size_is_scaled_to_the_display_scale(int dpi, int width, int height) =>
        Assert.Equal(new Size(width, height), DialogSizing.Scale(new Size(980, 700), dpi));

    [Fact]
    public void A_window_is_centered_over_its_owner_and_kept_inside_the_working_area()
    {
        var area = new Rectangle(0, 0, 1366, 728);

        Assert.Equal(new Point(433, 114), DialogSizing.Place(new Size(500, 500), area, new Rectangle(0, 0, 1366, 728)));       // centered
        Assert.Equal(new Point(0, 0), DialogSizing.Place(new Size(500, 500), area, new Rectangle(-300, -300, 400, 400)));      // owner half outside on the left/top
        Assert.Equal(new Point(866, 228), DialogSizing.Place(new Size(500, 500), area, new Rectangle(1000, 100, 1200, 1200)));  // the owner's center is off screen: still inside
        Assert.Equal(new Point(0, 0), DialogSizing.Place(new Size(2000, 1000), area, null));                                    // larger than the screen: top left, never off it
        Assert.Equal(new Point(433, 114), DialogSizing.Place(new Size(500, 500), area, null));                                   // no owner: the working area
    }

    [Theory]
    [MemberData(nameof(Monitors))]
    public void A_form_built_for_a_980_by_700_design_fits_every_monitor_at_every_scale(string monitor, int width, int height, int percent)
    {
        _ = monitor;
        Sta.Run(() =>
        {
            var area = new Rectangle(0, 0, width, height);
            using var form = new Form { FormBorderStyle = FormBorderStyle.Sizable };
            _ = form.Handle;

            // The program lays out in 96-DPI pixels, so a monitor at p% is asked with the design size scaled by p/100 against the physical area.
            DialogSizing.Apply(form, new Size(980, 700), area, dpi: 96 * percent / 100);

            Assert.True(form.Width <= area.Width && form.Height <= area.Height, $"{form.Size} in {area}");
            Assert.True(form.MinimumSize.Width <= area.Width && form.MinimumSize.Height <= area.Height);
            Assert.True(form.ClientSize.Width > 0 && form.ClientSize.Height > 0);
            var frame = DialogSizing.Chrome(form);
            var wanted = DialogSizing.Scale(new Size(980, 700), 96 * percent / 100);
            if (wanted.Width + frame.Width <= area.Width && wanted.Height + frame.Height <= area.Height)
            {
                Assert.Equal(wanted, form.ClientSize);                                         // when it fits it keeps the scaled design size
            }
        });
    }

    [Fact]
    public void A_window_that_asks_for_more_than_the_screen_is_moved_inside_it_and_a_smaller_minimum_follows()
    {
        Sta.Run(() =>
        {
            var area = new Rectangle(100, 50, 800, 600);
            using var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(700, 500) };
            _ = form.Handle;
            form.MinimumSize = new Size(1000, 900);

            DialogSizing.Apply(form, new Size(1400, 1000), area, dpi: 96);
            form.Location = new Point(700, 500);
            DialogSizing.Constrain(form, area);

            Assert.True(area.Contains(form.Bounds), $"{form.Bounds} is not inside {area}");
            Assert.True(form.MinimumSize.Width <= area.Width && form.MinimumSize.Height <= area.Height);
        });
    }

    // ------------------------------------------------------------ the field form

    private static FieldsDialog Fields(int count, bool note = false, bool extraButtons = true)
    {
        var fields = new List<DialogField>();
        if (note)
        {
            fields.Add(new NoteField("warning", "&Ostrzeżenie:", "Ostrzeżenie", Long("Ta zmiana wpłynie na wszystkich użytkowników udziału sieciowego.", 40)));
        }

        for (var i = 1; i <= count; i++)
        {
            fields.Add(new TextField("f" + i, "&Pole " + i + ":", "Pole " + i, "wartość " + i));
        }

        var dialog = new FieldsDialog(
            "Duży formularz", fields, "&Zapisz", "Zapisz", null,
            extraButtons: extraButtons ? [new ExtraButton("&Generuj hasło", "Generuj hasło", _ => { }), new ExtraButton("Pokaż ha&sło", "Pokaż hasło", _ => { }), new ExtraButton("&Kopiuj hasło", "Kopiuj hasło", _ => { })] : null);
        _ = dialog.Handle;
        return dialog;
    }

    private static void AssertFieldFormReachable(FieldsDialog dialog, Rectangle area)
    {
        dialog.FitToContent(area);
        dialog.PerformLayout();
        Assert.True(dialog.Width <= area.Width && dialog.Height <= area.Height, $"{dialog.Size} in {area}");
        Assert.True(dialog.ButtonRowPanel.Bottom <= dialog.ClientSize.Height, "the button row is below the window");
        Assert.True(dialog.ButtonRowPanel.Top >= dialog.ContentPanel.Bottom - 1, "the button row overlaps the scrolling content");
        foreach (var button in dialog.ButtonRowPanel.Controls.OfType<Button>())
        {
            AssertInside(button, dialog, button.AccessibleName ?? button.Text);
            Assert.True(button.Enabled && button.TabStop);
        }
    }

    [Theory]
    [MemberData(nameof(Monitors))]
    public void A_long_field_form_scrolls_and_keeps_its_buttons_on_screen_on_every_monitor(string monitor, int width, int height, int percent)
    {
        _ = monitor;
        InLanguage("pl", () => Sta.Run(() =>
        {
            using var dialog = Fields(40, note: true);

            AssertFieldFormReachable(dialog, AreaOf(width, height, percent));

            Assert.True(dialog.ContentPanel.AutoScroll);
            Assert.True(dialog.ContentPanel.DisplayRectangle.Height > dialog.ContentPanel.ClientSize.Height, "40 fields cannot fit: the content scrolls");
        }));
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_short_field_form_is_not_inflated_and_a_small_desktop_squeezes_a_tall_one_without_losing_the_buttons(string language)
    {
        InLanguage(language, () => Sta.Run(() =>
        {
            using var small = Fields(3, extraButtons: false);
            small.FitToContent(new Rectangle(0, 0, 1920, 1040));
            small.PerformLayout();
            Assert.True(small.Height < 400, $"3 fields need {small.Height} px");
            Assert.True(small.ContentPanel.DisplayRectangle.Height <= small.ContentPanel.ClientSize.Height + 1, "no scroll bar for three fields");

            using var tall = Fields(12);
            foreach (var area in new[] { new Rectangle(0, 0, 800, 480), new Rectangle(0, 0, 640, 400), new Rectangle(0, 0, 480, 360) })
            {
                AssertFieldFormReachable(tall, area);
            }
        }));
    }

    [Fact]
    public void A_wide_button_row_wraps_instead_of_leaving_the_window()
    {
        InLanguage("pl", () => Sta.Run(() =>
        {
            using var dialog = Fields(2);

            AssertFieldFormReachable(dialog, new Rectangle(0, 0, 420, 600));

            var lines = dialog.ButtonRowPanel.Controls.OfType<Button>().Select(b => b.Top).Distinct().Count();
            Assert.True(lines >= 2, "five buttons do not fit one line at this width: the row wraps");
        }));
    }

    [Fact]
    public void A_long_note_is_as_tall_as_its_text_up_to_a_limit_and_then_scrolls_inside_its_own_box()
    {
        InLanguage("en", () => Sta.Run(() =>
        {
            using var dialog = new FieldsDialog(
                "Notes", [new NoteField("short", "&Short:", "Short", "One line."), new NoteField("long", "&Long:", "Long", Long("This sentence repeats to make a very long warning.", 120))], "&OK", "OK");
            _ = dialog.Handle;
            var shortBox = (TextBox)dialog.ControlFor("short");
            var longBox = (TextBox)dialog.ControlFor("long");

            Assert.True(shortBox.ReadOnly && shortBox.Multiline && shortBox.TabStop && shortBox.ScrollBars == ScrollBars.Vertical);
            Assert.True(longBox.ReadOnly && longBox.Multiline && longBox.TabStop && longBox.ScrollBars == ScrollBars.Vertical);
            Assert.True(longBox.Height > shortBox.Height);                                    // the text decides the height
            Assert.True(longBox.Height <= 13 * longBox.Font.Height + 40);                      // but a very long one stops growing and scrolls
            Assert.True(shortBox.Height >= 3 * shortBox.Font.Height);
        }));
    }

    // ------------------------------------------------------------ the confirmation

    private static ConfirmSpec Spec(string message, int items, bool destructive) =>
        new("Potwierdzenie", message, ["&Wykonaj", "Wykonaj &inaczej"], destructive, items == 0 ? null : "&Elementy:", "Elementy",
            items == 0 ? null : Enumerable.Range(1, items).Select(i => "Pakiet numer " + i + " – " + Long("zależność", 6)).ToList());

    private static void AssertConfirmReachable(ConfirmDialog dialog, Rectangle area, bool contentMustNotScroll)
    {
        dialog.FitToContent(area);
        dialog.PerformLayout();
        Assert.True(dialog.Width <= area.Width && dialog.Height <= area.Height, $"{dialog.Size} in {area}");
        Assert.True(dialog.ButtonRowPanel.Bottom <= dialog.ClientSize.Height, "the buttons are below the window");
        Assert.True(dialog.ButtonRowPanel.Top >= dialog.ContentPanel.Bottom - 1, "the buttons overlap the content");
        foreach (var button in dialog.ButtonRowPanel.Controls.OfType<Button>())
        {
            AssertInside(button, dialog, button.AccessibleName ?? button.Text);
        }

        Assert.True(dialog.MessageText.Width <= dialog.ClientSize.Width);
        Assert.True(dialog.MessageText.Height >= 3 * dialog.MessageText.Font.Height, "the message shows at least three lines");
        if (dialog.ListControl is { } list)
        {
            Assert.True(list.Height >= 3 * (list.Font.Height + 5), "the list shows at least three rows");
            Assert.True(list.Width <= dialog.ClientSize.Width);
        }

        if (contentMustNotScroll)
        {
            Assert.True(dialog.ContentPanel.DisplayRectangle.Height <= dialog.ContentPanel.ClientSize.Height + 1, "everything fits without scrolling the panel");
        }
    }

    [Theory]
    [MemberData(nameof(Monitors))]
    public void A_confirmation_with_a_long_message_and_a_long_list_fits_every_monitor_with_its_buttons_reachable(string monitor, int width, int height, int percent)
    {
        _ = monitor;
        InLanguage("pl", () => Sta.Run(() =>
        {
            var area = AreaOf(width, height, percent);
            using var dialog = ConfirmDialog.Create(Spec(Long("Ta długa wiadomość opisuje skutki operacji na NAS-ie i ostrzega przed utratą danych.", 25), 60, destructive: true));
            _ = dialog.Handle;

            AssertConfirmReachable(dialog, area, contentMustNotScroll: area.Height >= 700);
        }));
    }

    [Fact]
    public void A_confirmation_keeps_a_message_that_is_too_long_scrollable_and_a_list_of_hundreds_scrollable()
    {
        InLanguage("en", () => Sta.Run(() =>
        {
            var message = Long("A very long explanation that cannot fit.", 400);
            using var dialog = ConfirmDialog.Create(Spec(message, 500, destructive: false));
            _ = dialog.Handle;

            AssertConfirmReachable(dialog, new Rectangle(0, 0, 1280, 680), contentMustNotScroll: false);

            Assert.True(dialog.MessageText.ReadOnly && dialog.MessageText.Multiline && dialog.MessageText.TabStop && dialog.MessageText.ScrollBars == ScrollBars.Vertical);
            Assert.Equal(message, dialog.MessageText.Text);                                    // none of it was cut
            Assert.Equal(500, dialog.ListControl!.Items.Count);                                // all items are there; the list scrolls
            Assert.Equal(View.Details, dialog.ListControl.View);
            Assert.True(dialog.ListControl.FullRowSelect && !dialog.ListControl.HideSelection);
        }));
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_short_confirmation_is_small_and_its_safe_defaults_are_unchanged(string language)
    {
        InLanguage(language, () => Sta.Run(() =>
        {
            var spec = Spec("Usunąć ten plik?", 0, destructive: true);
            using var destructive = ConfirmDialog.Create(spec);
            using var plain = ConfirmDialog.Create(spec with { CancelIsDefault = false });
            _ = destructive.Handle;
            _ = plain.Handle;
            destructive.FitToContent(new Rectangle(0, 0, 1920, 1040));

            Assert.True(destructive.Height < 350, $"a one-line question needs {destructive.Height} px");
            Assert.True(destructive.Width < 700);
            Assert.Same(destructive.CancelButton, destructive.AcceptButton);                      // Enter cancels a destructive question
            Assert.Same(destructive.CancelButton, destructive.ActiveControl);                      // and the first focus is on Cancel
            Assert.Same(plain.ButtonRowPanel.Controls.OfType<Button>().First(), plain.AcceptButton);   // otherwise Enter takes the first action
            Assert.Same(plain.CancelButton, plain.ButtonRowPanel.Controls.OfType<Button>().Last());
            Assert.Equal(DialogResult.Cancel, ((Button)plain.CancelButton!).DialogResult);         // Esc cancels
            Assert.Null(destructive.ListControl);
            Assert.All(destructive.ButtonRowPanel.Controls.OfType<Button>(), b => Assert.True(b.TabStop && !string.IsNullOrWhiteSpace(b.AccessibleName)));
            Assert.Equal([0, 1, 2], destructive.ButtonRowPanel.Controls.Cast<Control>().Select(c => c.TabIndex).ToArray());
        }));
    }

    [Fact]
    public void A_confirmation_in_either_language_shows_the_whole_message_in_a_focusable_read_only_box()
    {
        var polish = "Ta operacja usunie wszystkie wybrane pozycje wraz z zawartością i nie można jej cofnąć. " + Long("Dodatkowy opis skutków.", 20);
        var english = "This will remove every selected item with its content and cannot be undone. " + Long("Extra effects.", 20);
        foreach (var (code, text) in new[] { ("pl", polish), ("en", english) })
        {
            InLanguage(code, () => Sta.Run(() =>
            {
                using var dialog = ConfirmDialog.Create(Spec(text, 0, destructive: false));
                _ = dialog.Handle;
                dialog.FitToContent(new Rectangle(0, 0, 1366, 728));

                Assert.Equal(text, dialog.MessageText.Text);
                Assert.True(dialog.MessageText.ReadOnly && dialog.MessageText.TabStop && !string.IsNullOrWhiteSpace(dialog.MessageText.AccessibleName));
                Assert.True(dialog.MessageText.Height > 3 * dialog.MessageText.Font.Height, "a message of several lines gets more than the minimum");
            }));
        }
    }

    // ------------------------------------------------------------ the shared setup

    [Fact]
    public void The_shared_window_setup_applies_the_rule_for_the_active_monitor()
    {
        Sta.Run(() =>
        {
            using var form = new Form();
            DialogUi.Setup(form, "Okno", new Size(1240, 740));
            var area = DialogSizing.WorkingAreaFor(null);

            Assert.True(form.Width <= area.Width && form.Height <= area.Height, $"{form.Size} in {area}");
            Assert.Equal(form.Size, form.MinimumSize);
            Assert.True(form.MaximizeBox);
            Assert.Equal(FormStartPosition.CenterParent, form.StartPosition);
        });
    }
}
