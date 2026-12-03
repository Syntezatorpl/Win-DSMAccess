using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Containers;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// A record that holds a secret must not print it, so a draft or a session in a log line, an
/// exception text or a failing assertion cannot leak it. Formerly only <c>UserDraft</c> and <c>UserEdit</c> did; the others printed the
/// session id, the device id, the token, the stored values, the encryption key, the sharing link and the environment values.
/// </summary>
public sealed class SecretRecordPrintingTests
{
    private const string Sentinel = "SENTINEL-Record-Zq7";

    private static readonly (Type Type, Func<string, object> Make)[] Registered =
    [
        (typeof(LoginResult), s => new LoginResult(s + "-sid", s + "-did", s + "-token")),
        (typeof(StoredDsmSession), s => new StoredDsmSession(s + "-sid", s + "-token")),
        (typeof(SecureSignInStatus), s => new SecureSignInStatus(SecureSignInState.Waiting, s + "-token", 42)),
        (typeof(SecretChange), s => SecretChange.Set(s)),
        (typeof(SecretRead), s => SecretRead.Of(s)),
        (typeof(SignInPersistence), s => new SignInPersistence(
            "tester", NasConnectionTarget.Direct(new DsmEndpoint(true, "nas.invalid", 5001)), true,
            SecretChange.Set(s + "-pw"), SecretChange.Set(s + "-session"), SecretChange.Set(s + "-device"))),
        (typeof(UserDraft), s => new UserDraft("anna", s, "d", "e", ["users"])),
        (typeof(UserEdit), s => new UserEdit("anna", s, "e", "d")),
        (typeof(ShareDraft), s => new ShareDraft("docs", "/volume1", "d", true, false, false, false, false, false, 0, false, false, false, s)),
        (typeof(EnvironmentVariable), s => new EnvironmentVariable("DB_PASSWORD", s)),
        (typeof(ContainerDraft), s => new ContainerDraft("web", "nginx:latest", "", false, false, 512, [], [], [new EnvironmentVariable("API_TOKEN", s)])),
        (typeof(SharingLink), s => new SharingLink("id1", "https://nas.invalid/sharing/" + s, "/docs/a.txt", "a.txt", false, true, null, null, "valid")),
        (typeof(TextField), s => new TextField("password", "&Hasło:", "Hasło", s, true)),
    ];

    // Members whose name says "secret" (a string password, DSM session id "Sid", device id "Did", token, encryption key, one-time code, cookie). A record with one of them must
    // print itself. A terminal session id (an identifier of an exec session, not a credential) is deliberately not in the list.
    private static readonly Regex SecretName = new(
        @"^(passw(or)?d|pwd|secret|sid|did|synotoken|token|encryptionkey|encpasswd|otp|otpcode|cookie|apikey)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static TheoryData<string> RegisteredNames
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var entry in Registered)
            {
                data.Add(entry.Type.Name);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RegisteredNames))]
    public void A_record_with_a_secret_prints_no_secret(string typeName)
    {
        var entry = Registered.Single(r => r.Type.Name == typeName);
        var instance = entry.Make(Sentinel);

        var text = instance.ToString();

        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.DoesNotContain("SENTINEL", text);
    }

    [Fact]
    public void A_record_still_says_what_it_is_without_the_secret()
    {
        Assert.Contains("Kind = Set", SecretChange.Set(Sentinel).ToString());
        Assert.Contains("***", SecretChange.Set(Sentinel).ToString());
        Assert.Contains("(none)", SecretChange.Keep.ToString());
        Assert.Contains("Status = Success", SecretRead.Of(Sentinel).ToString());
        Assert.Contains("Key = DB_PASSWORD", new EnvironmentVariable("DB_PASSWORD", Sentinel).ToString());
        Assert.Contains("(empty)", new EnvironmentVariable("TZ", string.Empty).ToString());
        Assert.Contains("Path = /docs/a.txt", Registered.Single(r => r.Type == typeof(SharingLink)).Make(Sentinel).ToString());
        Assert.Contains("Password = True", Registered.Single(r => r.Type == typeof(TextField)).Make(Sentinel).ToString());
    }

    [Fact]
    public void A_plain_text_field_still_prints_its_initial_text()
    {
        Assert.Contains("Initial = anna", new TextField("name", "&N:", "N", "anna").ToString());
    }

    [Fact]
    public void Every_record_of_the_program_with_a_secret_named_string_member_prints_itself()
    {
        var offenders = new List<string>();
        foreach (var assembly in new[] { typeof(DsmTransport).Assembly, typeof(DialogUi).Assembly })
        {
            foreach (var type in assembly.GetTypes().Where(IsRecord))
            {
                var secretMembers = type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Where(p => p.PropertyType == typeof(string) && SecretName.IsMatch(p.Name)).Select(p => p.Name).ToList();
                if (secretMembers.Count > 0 && !PrintsItself(type))
                {
                    offenders.Add($"{type.FullName} ({string.Join(", ", secretMembers)})");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "records with a secret-named string member that print it through the compiler-generated ToString (override PrintMembers and add the type to the registry above): " + string.Join("; ", offenders));
    }

    [Fact]
    public void The_registry_is_not_stale_every_registered_type_is_a_record()
    {
        Assert.All(Registered, r => Assert.True(IsRecord(r.Type), r.Type.Name + " is not a record"));
        Assert.True(Registered.Length >= 13);
    }

    private static bool IsRecord(Type type) =>
        type.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, [typeof(StringBuilder)]) is not null
        || type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Any(m => m.Name == "PrintMembers" && m.GetParameters() is [{ ParameterType: var p }] && p == typeof(StringBuilder));

    private static bool PrintsItself(Type type)
    {
        static bool UserDefined(MethodInfo? method) => method is not null && method.GetCustomAttribute<CompilerGeneratedAttribute>() is null;
        var print = type.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, [typeof(StringBuilder)]);
        var toString = type.GetMethod("ToString", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, Type.EmptyTypes);
        return UserDefined(print) || UserDefined(toString);
    }
}

/// <summary>
/// The secret fields of the program's own windows, checked in process (handles created, windows never shown, no input, no clipboard): masked when
/// they must be, one-time codes typed in the clear on purpose, and no typed secret anywhere in the accessible names, descriptions or texts of the window.
/// What a real keyboard, UI Automation of the shown window and a screen reader do is not covered by these tests.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class SecretFieldSurfaceTests
{
    private const int EmGetPasswordChar = 0x00D2;
    private const string Typed = "SENTINEL-Typed-Zq7!";

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    private static bool IsNativePassword(Control box) => SendMessage(box.Handle, EmGetPasswordChar, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero;

    private static TextBox BoxNamed(Control root, string accessibleName) =>
        NavigationRig.All(root).OfType<TextBox>().Single(b => b.AccessibleName == accessibleName);

    /// <summary>Every accessible name, description, text and tooltip-like property of the window, except the text of the boxes that are meant to hold the secret.</summary>
    private static IEnumerable<string> SurfaceTexts(Control root, params TextBox[] secretBoxes)
    {
        foreach (var control in new[] { root }.Concat(NavigationRig.All(root)))
        {
            yield return control.AccessibleName ?? string.Empty;
            yield return control.AccessibleDescription ?? string.Empty;
            if (!secretBoxes.Contains(control))
            {
                yield return control.Text ?? string.Empty;
            }
        }
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_one_time_code_is_typed_in_the_clear_by_design_and_never_leaves_its_box(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var form = new TwoFactorForm(previousCodeWasWrong: false);
            _ = form.Handle;
            var box = BoxNamed(form, Strings.TfaCodeName);

            Assert.False(IsNativePassword(box), "a one-time code is typed in the clear so that it can be checked by ear before it is sent");
            Assert.Equal(32, box.MaxLength);
            Assert.Equal(AutoCompleteMode.None, box.AutoCompleteMode);

            box.Text = Typed;

            Assert.Equal(Typed, form.Code);
            Assert.DoesNotContain(SurfaceTexts(form, box), t => t.Contains("SENTINEL", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_forced_password_change_is_masked_and_neither_the_old_nor_the_new_password_is_anywhere_else(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var form = new PasswordChangeForm("tester", "SENTINEL-Current-1", previousError: null);
            _ = form.Handle;
            var fresh = BoxNamed(form, Strings.PwChangeNewName);
            var confirm = BoxNamed(form, Strings.PwChangeConfirmName);

            Assert.True(IsNativePassword(fresh) && IsNativePassword(confirm));

            fresh.Text = Typed;
            confirm.Text = Typed;

            Assert.True(IsNativePassword(fresh) && IsNativePassword(confirm), "typing must not unmask a password field");
            Assert.DoesNotContain(SurfaceTexts(form, fresh, confirm), t => t.Contains("SENTINEL", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_sharing_link_password_is_masked_and_the_link_box_is_a_read_only_focusable_field_that_only_the_user_copies(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var (_, transport) = AdminWriteFixture.Setup();
            using var form = new ShareCreateForm(new FileStationService(transport), new FileStationItem("a.txt", "/docs/a.txt", false, 1, null), () => new DateTime(2026, 11, 21));
            _ = form.Handle;
            var password = BoxNamed(form, Strings.SharePasswordName);
            var link = BoxNamed(form, Strings.ShareUrlName);

            Assert.True(IsNativePassword(password));
            Assert.True(link.ReadOnly && link.TabStop, "the link box is read only and reachable with Tab");
            Assert.False(IsNativePassword(link), "a link is shown to be read and copied; hiding it would defeat its purpose");

            password.Text = Typed;

            Assert.True(IsNativePassword(password));
            Assert.DoesNotContain(SurfaceTexts(form, password), t => t.Contains("SENTINEL", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_field_dialog_password_field_starts_masked_also_with_a_kept_draft_and_holds_the_text_nowhere_else(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            using var dialog = new FieldsDialog(
                "Test",
                [new TextField("key", "&Klucz:", "Klucz szyfrowania", Typed, Password: true), new TextField("name", "&Nazwa:", "Nazwa", "docs")],
                "&OK", "OK", _ => null);
            _ = dialog.Handle;
            var key = (TextBox)dialog.ControlFor("key");

            Assert.True(dialog.IsPasswordMasked("key"));
            Assert.True(IsNativePassword(key));
            Assert.False(IsNativePassword((TextBox)dialog.ControlFor("name")));
            Assert.DoesNotContain(SurfaceTexts(dialog, key), t => t.Contains("SENTINEL", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void An_environment_value_is_plain_unless_the_user_marks_it_secret_and_the_mark_is_a_named_check_box_next_to_it(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var (session, _) = DialogRig.Session("SYNO.Docker.Container");
            using var scope = session;
            using var form = new ContainerCreateForm(session) { Prompts = new RecordingPrompts() };
            _ = form.Handle;
            form.AddVariable();
            form.AddVariable();
            var (key1, value1) = form.VariableRowAt(0);
            var (_, value2) = form.VariableRowAt(1);
            var secret1 = form.VariableSecretAt(0);
            var secret2 = form.VariableSecretAt(1);

            // Nothing is assumed secret: unchecked, plain, readable.
            Assert.False(secret1.Checked || secret2.Checked);
            Assert.False(IsNativePassword(value1) || IsNativePassword(value2));

            // The check box is named for its row, described, reachable with Tab and follows its value box with nothing in between.
            Assert.Equal(Strings.CtCreateVariableSecretName(1), secret1.AccessibleName);
            Assert.Equal(Strings.CtCreateVariableSecretName(2), secret2.AccessibleName);
            Assert.Equal(Strings.CtCreateVariableSecretHint, secret1.AccessibleDescription);
            Assert.False(string.IsNullOrWhiteSpace(secret1.Text));
            Assert.True(secret1.TabStop);
            Assert.Equal(value1.TabIndex + 1, secret1.TabIndex);
            Assert.Equal(value2.TabIndex + 1, secret2.TabIndex);
            Assert.Same(value1.Parent, secret1.Parent);

            // Marking one value secret makes exactly that field a password control and keeps its text; unmarking returns it.
            key1.Text = "DB_PASSWORD";
            value1.Text = Typed;
            value2.Text = "UTC";
            secret1.Checked = true;

            Assert.True(IsNativePassword(value1));
            Assert.False(IsNativePassword(value2));
            Assert.Equal(Typed, value1.Text);

            secret1.Checked = false;

            Assert.False(IsNativePassword(value1));
            Assert.Equal(Typed, value1.Text);
        });
    }

    [Fact]
    public void A_validation_message_about_a_secret_environment_row_never_repeats_its_value()
    {
        NavigationRig.InLanguage("en", () =>
        {
            var (session, _) = DialogRig.Session("SYNO.Docker.Container");
            using var scope = session;
            var prompts = new RecordingPrompts();
            using var form = new ContainerCreateForm(session) { Prompts = prompts };
            _ = form.Handle;
            form.NameBox.Text = "web";
            form.ImageBox.Items.Add("nginx:latest");
            form.ImageBox.SelectedIndex = 1;
            form.AddVariable();
            var (_, value) = form.VariableRowAt(0);
            value.Text = Typed;                                  // a value without a name: the row is refused
            form.VariableSecretAt(0).Checked = true;

            Assert.False(form.Check());

            Assert.Contains("environment variable 1", prompts.Warnings.Single().Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SENTINEL", prompts.Warnings.Single().Message);
            Assert.DoesNotContain("SENTINEL", form.Summary.Text);
            Assert.True(IsNativePassword(value), "the refused row keeps its value masked");
            Assert.Equal(Typed, value.Text);                     // and keeps what was typed
        });
    }
}
