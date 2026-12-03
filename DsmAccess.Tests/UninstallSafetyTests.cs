using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Builders of the JSON that DSM serves in <c>uninstall_pages</c> (before percent-encoding).</summary>
internal static class WizardJson
{
    public static string Opt(string key, string desc, string? isDefault = null) =>
        isDefault is null ? $$"""{"key":"{{key}}","desc":"{{desc}}"}""" : $$"""{"key":"{{key}}","desc":"{{desc}}","defaultValue":{{isDefault}}}""";

    public static string Single(string prompt, params string[] options) => $$"""{"type":"singleselect","desc":"{{prompt}}","subitems":[{{string.Join(',', options)}}]}""";

    public static string Multi(string prompt, params string[] options) => $$"""{"type":"multiselect","desc":"{{prompt}}","subitems":[{{string.Join(',', options)}}]}""";

    public static string Page(string title, params string[] items) => $$"""{"step_title":"{{title}}","items":[{{string.Join(',', items)}}]}""";

    public static string Pages(params string[] pages) => "[" + string.Join(',', pages) + "]";

    public static string Enc(string json) => Uri.EscapeDataString(json);

    /// <summary>The FFmpeg shape measured on DSM 7.4: one single choice with a default.</summary>
    public static readonly string WithDefault = Pages(Page("Uninstall package", Single("Keep or delete package settings.", Opt("wizard_keep_data", "<b>Uninstall only.</b> Keep existing files.", "true"), Opt("wizard_delete_data", "Erase all of the package data files.", "false"))));

    /// <summary>The same question without any default marker: the first option must not be chosen for the user.</summary>
    public static readonly string NoDefault = Pages(Page("Uninstall package", Single("Keep or delete package settings.", Opt("wizard_keep_data", "Uninstall only. Keep existing files."), Opt("wizard_delete_data", "Erase all of the package data files."))));
}

/// <summary>
/// The uninstall questions are decoded completely or not at all. Core only, no window.
/// The unreadable shapes are those that an earlier decoder turned into "no questions" (or into a wizard with a dropped input).
/// </summary>
public sealed class UninstallDecodingTests
{
    private static PackageCenterException Refused(string json, bool encode = true, bool expected = false) =>
        Assert.Throws<PackageCenterException>(() => PackageUninstallWizard.Decode(encode ? WizardJson.Enc(json) : json, expected));

    // ------------------------------------------------------------ unreadable input: never "no questions"

    [Theory]
    [InlineData("%ZZ%5B%5D")]            // not hex
    [InlineData("%5B%5D%")]              // dangling percent
    [InlineData("%5B%5D%4")]             // half an escape
    [InlineData("%FF%FE%5B")]            // not UTF-8
    [InlineData("%C3%28")]               // invalid continuation byte
    [InlineData("%ED%A0%80")]            // an encoded surrogate
    [InlineData("%+1%5B%5D")]            // sign is not a hex digit
    public void A_broken_percent_encoding_is_unreadable(string raw)
    {
        Assert.Equal(PackageIssue.WizardUnreadable, Assert.Throws<PackageCenterException>(() => PackageUninstallWizard.Decode(raw)).Issue);
        Assert.Equal(PackageIssue.WizardUnreadable, Assert.Throws<PackageCenterException>(() => PackageUninstallWizard.Decode(raw, expected: true)).Issue);
    }

    [Theory]
    [InlineData("""[{"step_title":"x","items":[{"desc":"a","type":"singleselect","subitems":[{"key":"k""")]          // truncated
    [InlineData("""[{"step_title":"x","items":[]},]""")]                                                              // trailing comma
    [InlineData("""[{"step_title":"x","items":[]}] []""")]                                                            // trailing content
    [InlineData("not json at all")]
    [InlineData("""[{"items":[],"items":[{"type":"singleselect","subitems":[{"key":"a"}]}]}]""")]                    // duplicate JSON property
    [InlineData("""[{"items":[{"type":"multiselect","type":"singleselect","subitems":[{"key":"a"}]}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":"a","key":"b"}]}]}]""")]
    [InlineData("""{"not":"an array"}""")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("""[1,2]""")]
    [InlineData("""[null]""")]
    [InlineData("""[[]]""")]
    [InlineData("""[{"items":[]}, "x"]""")]
    public void Malformed_json_or_an_unknown_root_is_unreadable_not_empty(string json)
    {
        Assert.Equal(PackageIssue.WizardUnreadable, Refused(json).Issue);
        Assert.Equal(PackageIssue.WizardUnreadable, Refused(json, expected: true).Issue);
    }

    // ------------------------------------------------------------ malformed field arrays

    [Theory]
    [InlineData("""[{"step_title":"x"}]""")]                                                                         // items missing
    [InlineData("""[{"step_title":"x","items":null}]""")]
    [InlineData("""[{"step_title":"x","items":{"a":1}}]""")]
    [InlineData("""[{"step_title":"x","items":"oops"}]""")]
    [InlineData("""[{"step_title":"x","items":[1]}]""")]
    [InlineData("""[{"step_title":"x","items":["text"]}]""")]
    [InlineData("""[{"items":[{"type":"singleselect","desc":"q"}]}]""")]                                             // subitems missing
    [InlineData("""[{"items":[{"type":"singleselect","desc":"q","subitems":null}]}]""")]
    [InlineData("""[{"items":[{"type":"singleselect","desc":"q","subitems":"oops"}]}]""")]
    [InlineData("""[{"items":[{"type":"singleselect","desc":"q","subitems":{"key":"a"}}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","desc":"q","subitems":[]}]}]""")]                                // no option at all
    [InlineData("""[{"items":[{"type":"multiselect","desc":"q","subitems":["a"]}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","desc":"q","subitems":[{"key":"a"}, 5]}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"desc":"no key"}]}]}]""")]                          // option identity
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":null,"desc":"x"}]}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":7,"desc":"x"}]}]}]""")]                       // a number is not a text key
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":"","desc":"x"}]}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":"   ","desc":"x"}]}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":" padded","desc":"x"}]}]}]""")]               // would be sent trimmed: another identity
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":"tab\there","desc":"x"}]}]}]""")]
    [InlineData("""[{"items":[{"type":"multiselect","subitems":[{"key":"a","desc":{"x":1}}]}]}]""")]                 // text that is a structure
    [InlineData("""[{"step_title":["x"],"items":[]}]""")]
    [InlineData("""[{"items":[{"desc":["x"]}]}]""")]
    [InlineData("""[{"items":[{"type":5,"desc":"x"}]}]""")]                                                          // type that is not a text
    [InlineData("""[{"items":[{"type":{"a":1},"desc":"x"}]}]""")]
    public void Malformed_field_arrays_options_and_values_are_unreadable(string json)
    {
        Assert.Equal(PackageIssue.WizardUnreadable, Refused(json).Issue);
        Assert.Equal(PackageIssue.WizardUnreadable, Refused(json, expected: true).Issue);
    }

    // ------------------------------------------------------------ unsupported interactive controls

    [Theory]
    [InlineData("textfield")]
    [InlineData("password")]
    [InlineData("radio")]
    [InlineData("checkbox")]
    [InlineData("combobox")]
    [InlineData("SingleSelect")]
    [InlineData("multi select")]
    [InlineData("button")]
    [InlineData("label")]        // nothing is measured about passive types: an unknown type is never assumed harmless
    public void An_item_of_an_unknown_type_blocks_the_uninstall_and_names_the_type(string type)
    {
        var json = WizardJson.Pages(WizardJson.Page("Uninstall", $$"""{"type":"{{type}}","desc":"Type DELETE to erase the data","key":"confirm_text","subitems":[{"key":"x","desc":"y"}]}"""));
        var ex = Refused(json);
        Assert.Equal(PackageIssue.WizardUnsupported, ex.Issue);
        Assert.Equal(type, ex.Subject);
    }

    [Theory]
    [InlineData("""{"desc":"Erase all data?","subitems":[{"key":"erase","desc":"Yes"}]}""", "subitems")]              // options without a control type
    [InlineData("""{"desc":"Confirmation","key":"confirm_text"}""", "key")]
    [InlineData("""{"desc":"Erase?","defaultValue":true}""", "defaultValue")]
    [InlineData("""{"type":"singleselect","desc":"q","key":"k","subitems":[{"key":"a"}]}""", "key")]
    [InlineData("""{"type":"multiselect","desc":"q","defaultValue":false,"subitems":[{"key":"a"}]}""", "defaultValue")]
    [InlineData("""{"type":"multiselect","desc":"q","subitems":[{"key":"a"}],"extra":{"a":1}}""", "extra")]            // unknown container
    [InlineData("""{"type":"multiselect","desc":"q","subitems":[{"key":"a"}],"fields":[{"key":"b"}]}""", "fields")]
    [InlineData("""{"Type":"multiselect","desc":"q","subitems":[{"key":"a"}]}""", "Type")]                             // another spelling of a known name
    [InlineData("""{"type":"multiselect","desc":"q","SubItems":[{"key":"a"}],"subitems":[{"key":"b"}]}""", "SubItems")]
    [InlineData("""{"type":"multiselect","desc":"q","subitems":[{"key":"a","children":[{"key":"b"}]}]}""", "children")] // nested options
    [InlineData("""{"type":"multiselect","desc":"q","subitems":[{"Key":"a","key":"b"}]}""", "Key")]
    public void Structures_that_could_hold_an_input_are_never_dropped_silently(string item, string subject)
    {
        var ex = Refused(WizardJson.Pages(WizardJson.Page("Uninstall", item)));
        Assert.Equal(PackageIssue.WizardUnsupported, ex.Issue);
        Assert.Equal(subject, ex.Subject);
    }

    [Fact]
    public void An_unknown_container_at_page_level_is_unsupported_and_unknown_scalars_are_ignored()
    {
        var ex = Refused("""[{"step_title":"x","items":[],"fields":[{"key":"hidden","type":"textfield"}]}]""");
        Assert.Equal(PackageIssue.WizardUnsupported, ex.Issue);
        Assert.Equal("fields", ex.Subject);

        // Scalar metadata that DSM may add (a style, an id) is presentation, not an input.
        var wizard = PackageUninstallWizard.Decode(WizardJson.Enc("""[{"step_title":"x","step_id":3,"style":"wide","items":[{"desc":"Plain text","icon":"info"}]}]"""))!;
        Assert.Equal(["Plain text"], Assert.Single(wizard.Steps).Explanations.ToArray());
    }

    [Fact]
    public void A_very_long_or_odd_type_name_is_shortened_and_single_line_in_the_subject()
    {
        var ex = Refused(WizardJson.Pages(WizardJson.Page("x", $$"""{"type":"{{new string('t', 200)}}\nbreak","desc":"q"}""")));
        Assert.Equal(PackageIssue.WizardUnsupported, ex.Issue);
        Assert.True(ex.Subject!.Length <= 41);
        Assert.DoesNotContain('\n', ex.Subject);
    }

    // ------------------------------------------------------------ duplicate option keys

    [Fact]
    public void A_repeated_option_key_is_inconsistent_inside_a_group_across_groups_and_across_steps()
    {
        var sameGroup = WizardJson.Pages(WizardJson.Page("A", WizardJson.Single("q", WizardJson.Opt("k", "One", "true"), WizardJson.Opt("k", "Two"))));
        var twoGroups = WizardJson.Pages(WizardJson.Page("A", WizardJson.Single("q", WizardJson.Opt("a", "One", "true"), WizardJson.Opt("b", "Two")), WizardJson.Multi("r", WizardJson.Opt("b", "Again"))));
        var twoSteps = WizardJson.Pages(
            WizardJson.Page("A", WizardJson.Multi("q", WizardJson.Opt("remove_config", "Remove settings"))),
            WizardJson.Page("B", WizardJson.Single("r", WizardJson.Opt("keep", "Keep", "true"), WizardJson.Opt("remove_config", "Erase"))));
        foreach (var (json, key) in new[] { (sameGroup, "k"), (twoGroups, "b"), (twoSteps, "remove_config") })
        {
            var ex = Refused(json);
            Assert.Equal(PackageIssue.WizardInconsistent, ex.Issue);
            Assert.Equal(key, ex.Subject);
        }

        // Keys are compared exactly as DSM sent them: these are two different identities (extra_values is case sensitive).
        var distinct = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.Pages(WizardJson.Page("A", WizardJson.Multi("q", WizardJson.Opt("Keep", "One"), WizardJson.Opt("keep", "Two"))))))!;
        Assert.Equal(2, distinct.DefaultAnswers().Count);
    }

    // ------------------------------------------------------------ custom renderers

    [Theory]
    [InlineData("""[{"custom_render_name":"remove_setting","custom_render_fn":"function(){}"}]""")]
    [InlineData("""[{"custom_render_name":"remove_setting","items":[]}]""")]                                          // name alone is enough
    [InlineData("""[{"step_title":"x","items":[],"custom_render_fn":null}]""")]
    [InlineData("""[{"items":[{"desc":"x","custom_render_fn":"function(){}"}]}]""")]                                   // on an item
    [InlineData("""[{"items":[{"type":"singleselect","subitems":[{"key":"a","custom_render_fn":"x"}]}]}]""")]          // on an option
    [InlineData("""[{"items":[{"Custom_Render_Fn":"function(){}"}]}]""")]
    [InlineData("""[{"items":[{"type":"textfield","custom_render_fn":"x"}]}]""")]                                      // reported before the type
    public void Pages_drawn_by_dsm_scripts_are_refused_wherever_the_marker_is(string json)
    {
        Assert.Equal(PackageIssue.WizardCustomRender, Refused(json).Issue);
        Assert.Equal(PackageIssue.WizardCustomRender, Refused(json, expected: true).Issue);
    }

    // ------------------------------------------------------------ genuinely no questions

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[{\"step_title\":\"x\",\"items\":[]}]")]                                  // a page that asks nothing
    [InlineData("[{\"items\":[{\"desc\":\"pkgmgr:uninstall_wizard_page_description\"}]}]")] // only a translation key: nothing to show
    public void A_package_that_asks_nothing_has_no_wizard(string? json)
    {
        var raw = json is null ? null : json == "" || json.Trim().Length == 0 ? json : WizardJson.Enc(json);
        Assert.Null(PackageUninstallWizard.Decode(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    public void But_a_package_that_advertises_pages_cannot_have_no_value(string? json)
    {
        var raw = json is null ? null : json.Trim().Length == 0 ? json : WizardJson.Enc(json);
        Assert.Equal(PackageIssue.WizardUnreadable, Assert.Throws<PackageCenterException>(() => PackageUninstallWizard.Decode(raw, expected: true)).Issue);
    }

    [Fact]
    public void An_empty_page_list_is_a_statement_that_nothing_is_asked_even_when_pages_are_advertised()
    {
        Assert.Null(PackageUninstallWizard.Decode(WizardJson.Enc("[]"), expected: true));
    }

    // ------------------------------------------------------------ valid shapes

    [Fact]
    public void A_valid_multi_step_wizard_keeps_order_ids_explanations_and_every_key()
    {
        var json = WizardJson.Pages(
            WizardJson.Page("Data", """{"desc":"pkgmgr:uninstall_wizard_page_description"}""", """{"desc":"<b>Note:</b> read this first."}""",
                WizardJson.Single("What about the data?", WizardJson.Opt("keep_data", "Keep", "true"), WizardJson.Opt("delete_data", "Erase"))),
            WizardJson.Page("Settings", WizardJson.Multi("Extras", WizardJson.Opt("remove_config", "Remove settings"), WizardJson.Opt("remove_logs", "Remove logs", "true")),
                WizardJson.Single("Which volume?", WizardJson.Opt("vol1", "Volume 1"), WizardJson.Opt("vol2", "Volume 2"), WizardJson.Opt("vol3", "Volume 3"))));
        var wizard = PackageUninstallWizard.Decode(WizardJson.Enc(json), expected: true)!;

        Assert.Equal([0, 1], wizard.Steps.Select(s => s.Id).ToArray());
        Assert.Equal(["Data", "Settings"], wizard.Steps.Select(s => s.Title).ToArray());
        Assert.Equal(["Note: read this first."], wizard.Steps[0].Explanations.ToArray());
        Assert.Equal(["0.2", "1.0", "1.1"], wizard.Fields.Select(f => f.Id).ToArray());
        Assert.Equal(["keep_data", "delete_data", "remove_config", "remove_logs", "vol1", "vol2", "vol3"], wizard.Fields.SelectMany(f => f.Options).Select(o => o.Key).ToArray());
        Assert.Equal(WizardDefaultState.Single, wizard.Fields.First().DefaultState);
        Assert.Equal(WizardDefaultState.NotApplicable, wizard.Fields.ElementAt(1).DefaultState);
        Assert.Equal(WizardDefaultState.Missing, wizard.Fields.Last().DefaultState);
        Assert.Equal(["Which volume?"], wizard.FieldsNeedingChoice.Select(f => f.Prompt).ToArray());
        Assert.Equal(
            new Dictionary<string, bool> { ["keep_data"] = true, ["delete_data"] = false, ["remove_config"] = false, ["remove_logs"] = true, ["vol1"] = false, ["vol2"] = false, ["vol3"] = false },
            wizard.DefaultAnswers());
    }

    [Fact]
    public void A_wizard_of_explanations_only_is_a_wizard_with_no_fields()
    {
        var wizard = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.Pages(WizardJson.Page("Info", """{"desc":"All task settings will be removed."}"""))))!;
        Assert.Empty(wizard.Fields);
        Assert.Empty(wizard.FieldsNeedingChoice);
        Assert.Equal(["All task settings will be removed."], wizard.Steps.Single().Explanations.ToArray());
        Assert.Empty(wizard.UnansweredChoices(new Dictionary<string, bool>()));
    }

    // ------------------------------------------------------------ defaults

    [Fact]
    public void Defaults_are_read_from_the_markers_only_never_from_position_or_text()
    {
        // The default is the SECOND option, and the texts say the opposite of what a guess would assume.
        var second = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.Pages(WizardJson.Page("x", WizardJson.Single("q", WizardJson.Opt("a", "Keep all data (recommended)"), WizardJson.Opt("b", "Erase everything", "true"))))))!;
        var field = second.Fields.Single();
        Assert.Equal(WizardDefaultState.Single, field.DefaultState);
        Assert.Equal("b", field.PreselectedOption!.Key);
        Assert.Equal(new Dictionary<string, bool> { ["a"] = false, ["b"] = true }, second.DefaultAnswers());

        // No marker: nothing is chosen, however reassuring the first text sounds.
        var none = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.NoDefault))!.Fields.Single();
        Assert.Equal(WizardDefaultState.Missing, none.DefaultState);
        Assert.Null(none.PreselectedOption);
        Assert.True(none.NeedsExplicitChoice);
    }

    [Theory]
    [InlineData("true", "true", null)]                 // two markers
    [InlineData("true", "true", "true")]               // three
    [InlineData("true", "\"true\"", null)]             // one marker plus an unreadable one: DSM meant two
    [InlineData("\"true\"", "false", null)]            // only an unreadable marker
    [InlineData("1", "false", null)]
    [InlineData("{}", "false", null)]
    public void Several_or_unreadable_default_markers_select_nothing_and_require_a_choice(string first, string second, string? third)
    {
        var options = new List<string> { WizardJson.Opt("a", "One", first), WizardJson.Opt("b", "Two", second) };
        if (third is not null)
        {
            options.Add(WizardJson.Opt("c", "Three", third));
        }

        var wizard = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.Pages(WizardJson.Page("x", WizardJson.Single("q", [.. options])))))!;
        var field = wizard.Fields.Single();
        Assert.Equal(WizardDefaultState.Ambiguous, field.DefaultState);
        Assert.Null(field.PreselectedOption);
        Assert.True(field.NeedsExplicitChoice);
        Assert.All(wizard.DefaultAnswers().Values, on => Assert.False(on));
        Assert.Equal([field], wizard.UnansweredChoices(wizard.DefaultAnswers()).ToArray());
    }

    [Fact]
    public void A_multiple_choice_group_keeps_every_marker_as_a_visible_initial_state()
    {
        var wizard = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.Pages(WizardJson.Page("x", WizardJson.Multi("q", WizardJson.Opt("a", "One", "true"), WizardJson.Opt("b", "Two", "true"), WizardJson.Opt("c", "Three", "\"yes\""))))))!;
        Assert.Equal(new Dictionary<string, bool> { ["a"] = true, ["b"] = true, ["c"] = false }, wizard.DefaultAnswers());
        Assert.Empty(wizard.FieldsNeedingChoice);
    }

    [Fact]
    public void Options_that_read_the_same_are_told_apart_by_their_key()
    {
        var wizard = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.Pages(WizardJson.Page("x", WizardJson.Single("q", WizardJson.Opt("a", "Yes"), WizardJson.Opt("b", "yes"), WizardJson.Opt("c", "No"))))))!;
        Assert.Equal(["Yes (a)", "yes (b)", "No"], wizard.Fields.Single().Options.Select(o => o.Label).ToArray());
    }

    // ------------------------------------------------------------ answers

    [Fact]
    public void Answers_must_fit_the_wizard_exactly_and_choose_exactly_one_option_per_single_choice_group()
    {
        var wizard = PackageUninstallWizard.Decode(WizardJson.Enc(WizardJson.Pages(WizardJson.Page("x",
            WizardJson.Single("q", WizardJson.Opt("a", "One"), WizardJson.Opt("b", "Two")),
            WizardJson.Multi("r", WizardJson.Opt("c", "Three"), WizardJson.Opt("d", "Four"))))))!;
        var plan = new UninstallPlan("pkg", "apps", wizard);

        Assert.Equal(PackageIssue.WizardIncomplete, Assert.Throws<PackageCenterException>(() => plan.Approve(new Dictionary<string, bool> { ["a"] = false, ["b"] = false, ["c"] = true, ["d"] = false })).Issue);
        Assert.Equal(PackageIssue.WizardIncomplete, Assert.Throws<PackageCenterException>(() => plan.Approve(new Dictionary<string, bool> { ["a"] = true, ["b"] = true, ["c"] = false, ["d"] = false })).Issue);
        Assert.Equal(PackageIssue.WizardIncomplete, Assert.Throws<PackageCenterException>(() => plan.Approve(new Dictionary<string, bool> { ["a"] = true, ["c"] = false, ["d"] = false })).Issue);   // b missing
        Assert.Equal(PackageIssue.WizardInconsistent, Assert.Throws<PackageCenterException>(() => plan.Approve(new Dictionary<string, bool> { ["a"] = true, ["b"] = false, ["c"] = false, ["d"] = false, ["e"] = true })).Issue);
        Assert.Equal(PackageIssue.WizardIncomplete, Assert.Throws<PackageCenterException>(() => plan.ApproveWithoutQuestions()).Issue);

        var approval = plan.Approve(new Dictionary<string, bool> { ["d"] = true, ["c"] = false, ["b"] = true, ["a"] = false });
        Assert.Equal(["a", "b", "c", "d"], approval.ExtraValues!.Keys.ToArray());   // wizard order, whatever the order of the caller
        Assert.Equal(new[] { false, true, false, true }, approval.ExtraValues.Values.ToArray());
        Assert.Equal("apps", approval.DsmApps);
    }

    [Fact]
    public void A_plan_without_questions_approves_only_without_answers()
    {
        var plan = new UninstallPlan("pkg", "A B", null);
        var approval = plan.ApproveWithoutQuestions();
        Assert.Null(approval.ExtraValues);
        Assert.Equal("A B", approval.DsmApps);
        Assert.Equal(PackageIssue.WizardInconsistent, Assert.Throws<PackageCenterException>(() => plan.Approve(new Dictionary<string, bool> { ["a"] = true })).Issue);
    }
}

/// <summary>
/// From the listing to the uninstall request. A fake NAS records every request; whatever the package serves, the request that
/// uninstalls is sent only for a complete, validated, confirmed set of answers.
/// </summary>
public sealed class UninstallServiceTests
{
    private const string UninstallApi = "SYNO.Core.Package.Uninstallation";

    private static (FakeNas Nas, PackageService Service, DsmTransport Transport) Setup()
    {
        var nas = new FakeNas();
        nas.Apis["SYNO.Core.Package"] = new FakeApi("entry.cgi", 1, 2, "JSON");
        nas.Apis[UninstallApi] = new FakeApi("entry.cgi", 1, 1, "JSON");
        var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        nas.On(UninstallApi, "uninstall", """{"success":true}""");
        return (nas, new PackageService(transport), transport);
    }

    /// <summary>A JSON string literal for text that needs no escaping (percent-encoded data, ids).</summary>
    private static string Str(string text) => "\"" + text + "\"";

    /// <summary>One package listing; <paramref name="pagesLiteral"/> is the JSON literal of <c>uninstall_pages</c> (null: the property is absent).</summary>
    private static string Listing(string id, string? flag, string? pagesLiteral)
    {
        var additional = new List<string>();
        if (flag is not null)
        {
            additional.Add("\"is_uninstall_pages\":" + flag);
        }

        if (pagesLiteral is not null)
        {
            additional.Add("\"uninstall_pages\":" + pagesLiteral);
        }

        return "{\"success\":true,\"data\":{\"packages\":[{\"id\":\"Other\",\"additional\":{\"is_uninstall_pages\":false}},{\"id\":\"" + id + "\",\"additional\":{" + string.Join(',', additional) + "}}]}}";
    }

    private static PackageInfo Package(string id, string? flag) =>
        PackageInfo.Parse(JsonDocument.Parse("{\"id\":\"" + id + "\",\"additional\":{" + (flag is null ? string.Empty : "\"is_uninstall_pages\":" + flag + ",") + "\"dsm_apps\":\"X Y\"}}").RootElement)!;
    private static IEnumerable<RecordedRequest> Uninstalls(FakeNas nas) => nas.For(UninstallApi, "uninstall");

    // ------------------------------------------------------------ the package list

    [Fact]
    public void The_advertising_flag_has_three_states()
    {
        Assert.True(Package("p", "true").MayAskUninstallQuestions);
        Assert.True(Package("p", "true").HasUninstallPages);
        Assert.False(Package("p", "false").MayAskUninstallQuestions);
        Assert.True(Package("p", null).MayAskUninstallQuestions);          // not given: not known to be free of questions
        Assert.True(Package("p", "\"maybe\"").MayAskUninstallQuestions);   // given but unreadable
        Assert.False(Package("p", "\"no\"").MayAskUninstallQuestions);
    }

    // ------------------------------------------------------------ unreadable questions never reach the uninstall request

    public static TheoryData<string, PackageIssue> Unreadable() => new()
    {
        { "%ZZ", PackageIssue.WizardUnreadable },
        { "%5B%7B%22step_title%22", PackageIssue.WizardUnreadable },                                                     // truncated JSON
        { WizardJson.Enc("""{"not":"an array"}"""), PackageIssue.WizardUnreadable },
        { WizardJson.Enc("""[{"step_title":"x","items":{"a":1}}]"""), PackageIssue.WizardUnreadable },                  // malformed field array
        { WizardJson.Enc("""[{"items":[{"type":"singleselect","desc":"q","subitems":"x"}]}]"""), PackageIssue.WizardUnreadable },
        { WizardJson.Enc("""[{"items":[{"type":"textfield","desc":"Type DELETE","key":"c"}]}]"""), PackageIssue.WizardUnsupported },  // unknown interactive control
        { WizardJson.Enc(WizardJson.Pages(WizardJson.Page("A", WizardJson.Multi("q", WizardJson.Opt("k", "One"))), WizardJson.Page("B", WizardJson.Multi("r", WizardJson.Opt("k", "Two"))))), PackageIssue.WizardInconsistent },
        { WizardJson.Enc("""[{"custom_render_name":"x","custom_render_fn":"function(){}"}]"""), PackageIssue.WizardCustomRender },
    };

    [Theory]
    [MemberData(nameof(Unreadable))]
    public async Task An_advertised_but_unreadable_or_unsupported_wizard_blocks_the_uninstall_before_any_request(string pages, PackageIssue issue)
    {
        var (nas, service, transport) = Setup();
        using var _ = transport;
        nas.On("SYNO.Core.Package", "list", Listing("Plex", "true", Str(pages)));

        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => service.PrepareUninstallAsync(Package("Plex", "true")));

        Assert.Equal(issue, ex.Issue);
        Assert.Empty(Uninstalls(nas));
        Assert.Equal(["list"], nas.Requests.Where(r => r.Api != "SYNO.API.Info").Select(r => r.ApiMethod).ToArray());
    }

    [Fact]
    public async Task A_missing_or_mistyped_value_of_an_advertised_wizard_blocks_the_uninstall()
    {
        var (nas, service, transport) = Setup();
        using var _ = transport;
        var listings = new[]
        {
            Listing("Plex", "true", null),                                       // the value is absent
            Listing("Plex", "true", Str(string.Empty)),                          // empty
            Listing("Plex", "true", "null"),                                     // JSON null
            Listing("Plex", "true", """[{"items":[]}]"""),                       // an array where DSM promises an escaped string
            Listing("Plex", "true", "{}"),
        };
        nas.On("SYNO.Core.Package", "list", listings);
        for (var attempt = 0; attempt < listings.Length; attempt++)
        {
            var ex = await Assert.ThrowsAsync<PackageCenterException>(() => service.PrepareUninstallAsync(Package("Plex", "true")));
            Assert.Equal(PackageIssue.WizardUnreadable, ex.Issue);
        }
        Assert.Empty(Uninstalls(nas));
    }

    [Fact]
    public async Task An_unknown_flag_reads_the_questions_and_a_missing_value_then_means_none()
    {
        var (nas, service, transport) = Setup();
        using var _ = transport;
        nas.On("SYNO.Core.Package", "list", Listing("Plex", null, null), Listing("Plex", null, Str(WizardJson.Enc("""[{"items":[{"type":"textfield","key":"c"}]}]"""))), Listing("Plex", null, Str(WizardJson.Enc(WizardJson.WithDefault))));

        var plain = await service.PrepareUninstallAsync(Package("Plex", null));
        await Assert.ThrowsAsync<PackageCenterException>(() => service.PrepareUninstallAsync(Package("Plex", null)));
        var asks = await service.PrepareUninstallAsync(Package("Plex", null));

        Assert.Null(plain.Wizard);
        Assert.NotNull(asks.Wizard);
        Assert.Equal(3, nas.For("SYNO.Core.Package", "list").Count());
        Assert.Empty(Uninstalls(nas));
    }

    [Fact]
    public async Task A_package_known_to_have_no_questions_costs_no_request_and_uninstalls_with_the_plain_confirmation()
    {
        var (nas, service, transport) = Setup();
        using var _ = transport;

        var plan = await service.PrepareUninstallAsync(Package("Plain", "false"));
        Assert.Null(plan.Wizard);
        Assert.Empty(nas.Requests);

        await service.UninstallAsync(plan.ApproveWithoutQuestions());

        var request = Assert.Single(Uninstalls(nas));
        Assert.Equal("\"Plain\"", request.Params["id"]);
        Assert.Equal("\"X Y\"", request.Params["dsm_apps"]);
        Assert.False(request.Params.ContainsKey("extra_values"));
        Assert.Equal(HttpMethod.Get, request.Method);
    }

    [Fact]
    public async Task A_valid_empty_list_means_no_questions_and_two_packages_with_one_id_are_refused()
    {
        var (nas, service, transport) = Setup();
        using var _ = transport;
        var empty = Listing("Plex", "true", Str(WizardJson.Enc("[]")));
        nas.On("SYNO.Core.Package", "list", empty, empty, """{"success":true,"data":{"packages":[{"id":"Plex","additional":{"uninstall_pages":"%5B%5D"}},{"id":"PLEX","additional":{"uninstall_pages":"%5B%5D"}}]}}""");
        Assert.Null((await service.PrepareUninstallAsync(Package("Plex", "true"))).Wizard);
        Assert.Null(await service.GetUninstallWizardAsync("plex"));
        var ex = await Assert.ThrowsAsync<DsmException>(() => service.GetUninstallWizardAsync("Plex"));
        Assert.Equal(DsmErrorKind.InvalidResponse, ex.Kind);
        var missing = await Assert.ThrowsAsync<DsmException>(() => service.GetUninstallWizardAsync("Nobody"));
        Assert.Equal(DsmErrorKind.InvalidResponse, missing.Kind);
        Assert.Empty(Uninstalls(nas));
    }

    // ------------------------------------------------------------ the request carries exactly the approved answers

    [Fact]
    public async Task The_request_carries_the_approved_answers_as_a_json_string_in_wizard_order()
    {
        var (nas, service, transport) = Setup();
        using var _ = transport;
        nas.On("SYNO.Core.Package", "list", Listing("Plex", "true", Str(WizardJson.Enc(WizardJson.WithDefault))));

        var plan = await service.PrepareUninstallAsync(Package("Plex", "true"));
        await service.UninstallAsync(plan.Approve(plan.Wizard!.DefaultAnswers()));

        var request = Assert.Single(Uninstalls(nas));
        var inner = JsonSerializer.Deserialize<string>(request.Params["extra_values"])!;
        Assert.Equal("""{"wizard_keep_data":true,"wizard_delete_data":false}""", inner);
    }

    [Fact]
    public async Task A_default_less_wizard_cannot_be_approved_with_its_own_defaults()
    {
        var (nas, service, transport) = Setup();
        using var _ = transport;
        nas.On("SYNO.Core.Package", "list", Listing("Plex", "true", Str(WizardJson.Enc(WizardJson.NoDefault))));

        var plan = await service.PrepareUninstallAsync(Package("Plex", "true"));

        // The earlier behaviour: every answer false was sent as if the user had answered.
        var ex = Assert.Throws<PackageCenterException>(() => plan.Approve(plan.Wizard!.DefaultAnswers()));
        Assert.Equal(PackageIssue.WizardIncomplete, ex.Issue);
        Assert.Equal("Keep or delete package settings.", ex.Subject);
        Assert.Empty(Uninstalls(nas));
    }
}

/// <summary>Runs work on a single-threaded-apartment thread, as Windows Forms controls need; a failure keeps its original exception.</summary>
internal static class Sta
{
    public static T Run<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return result;
    }

    public static void Run(Action work) => Run(() =>
    {
        work();
        return 0;
    });
}

/// <summary>
/// The wizard window. Controls are created and their handles exist, but the window is never shown, so nothing touches the desktop
/// and no keyboard is injected. What a real keyboard and screen reader do in a shown window is not covered by these tests.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class UninstallWizardFormTests
{
    private static readonly BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private static void InLanguage(string code, Action work)
    {
        try
        {
            Strings.SetLanguage(code);
            Sta.Run(work);
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    private static PackageUninstallWizard Wizard(string json) => PackageUninstallWizard.Decode(WizardJson.Enc(json))!;

    private static UninstallWizardForm Open(PackageUninstallWizard wizard)
    {
        var form = new UninstallWizardForm("Plex", wizard);
        _ = form.Handle;
        return form;
    }

    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in All(child))
            {
                yield return nested;
            }
        }
    }

    private static List<RadioButton> Radios(Control root, string groupName) =>
        All(root).OfType<GroupBox>().Single(g => g.AccessibleName == groupName).Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<RadioButton>().ToList();

    private static void Enter(Control control) => typeof(Control).GetMethod("OnEnter", Hidden)!.Invoke(control, [EventArgs.Empty]);

    private static void Space(RadioButton radio) => typeof(Control).GetMethod("OnClick", Hidden)!.Invoke(radio, [EventArgs.Empty]);

    private static string Group(string prompt) => Strings.PkgWizardChoiceGroupName(prompt);

    private const string Prompt = "Keep or delete package settings.";

    // ------------------------------------------------------------ explicit choice

    [Fact]
    public void Without_a_default_nothing_is_chosen_and_the_uninstall_button_refuses_and_says_which_question()
    {
        InLanguage("pl", () =>
        {
            using var form = Open(Wizard(WizardJson.NoDefault));
            var radios = Radios(form, Group(Prompt));
            var asked = false;
            form.UseConfirmation((_, _, _, _) => asked = true);

            Assert.All(radios, r => Assert.False(r.Checked));
            Assert.All(form.Answers.Values, on => Assert.False(on));
            Assert.Equal([Prompt], form.UnansweredQuestions.ToArray());
            Assert.Contains("1", form.StatusText);

            Assert.False(form.Submit());

            Assert.False(asked);                                    // no confirmation, no answers handed out
            Assert.NotEqual(DialogResult.OK, form.DialogResult);
            Assert.Contains(Prompt, form.StatusText);
            Assert.Contains("Nic nie wysłano", form.StatusText);
            Assert.Same(radios[0], form.ActiveControl);             // the first option of the first unanswered group
            Assert.All(radios, r => Assert.False(r.Checked));       // and it is not chosen by arriving there
        });
    }

    [Fact]
    public void Only_a_single_marked_default_is_preselected_and_it_need_not_be_the_first()
    {
        InLanguage("en", () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(WizardJson.Page("x", WizardJson.Single("Which?", WizardJson.Opt("a", "First"), WizardJson.Opt("b", "Second", "true"), WizardJson.Opt("c", "Third"))))));
            var radios = Radios(form, Group("Which?"));

            Assert.Equal([false, true, false], radios.Select(r => r.Checked).ToArray());
            Assert.Equal(new Dictionary<string, bool> { ["a"] = false, ["b"] = true, ["c"] = false }, form.Answers);
            Assert.Empty(form.UnansweredQuestions);
            Assert.Equal(Strings.PkgWizardStatusReady, form.StatusText);
        });
    }

    [Theory]
    [InlineData("true", "true")]
    [InlineData("true", "\"true\"")]
    public void Several_or_unreadable_defaults_leave_the_group_unanswered_with_an_explanation(string first, string second)
    {
        InLanguage("en", () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(WizardJson.Page("x", WizardJson.Single("Which?", WizardJson.Opt("a", "First", first), WizardJson.Opt("b", "Second", second))))));
            var radios = Radios(form, Group("Which?"));

            Assert.All(radios, r => Assert.False(r.Checked));
            Assert.All(radios, r => Assert.Contains(Strings.PkgWizardAmbiguousDefaultNote, r.AccessibleDescription));
            Assert.Contains(All(form).OfType<Label>(), l => l.Text == Strings.PkgWizardAmbiguousDefaultNote);
            Assert.False(form.Submit());
        });
    }

    [Fact]
    public void A_missing_default_is_explained_in_the_group_and_on_the_screen()
    {
        InLanguage("pl", () =>
        {
            using var form = Open(Wizard(WizardJson.NoDefault));
            Assert.All(Radios(form, Group(Prompt)), r => Assert.Contains(Strings.PkgWizardNoDefaultNote, r.AccessibleDescription));
            Assert.Contains(All(form).OfType<Label>(), l => l.Text == Strings.PkgWizardNoDefaultNote);
            Assert.Contains("DSM nie wskazał odpowiedzi domyślnej", Strings.PkgWizardNoDefaultNote);
        });
    }

    // ------------------------------------------------------------ keyboard

    [Fact]
    public void Tabbing_through_an_unanswered_group_chooses_nothing_while_space_and_arrows_still_choose()
    {
        InLanguage("pl", () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(WizardJson.Page("x", WizardJson.Single("Which?", WizardJson.Opt("a", "First"), WizardJson.Opt("b", "Second"), WizardJson.Opt("c", "Third"))))));
            var radios = Radios(form, Group("Which?"));

            // The control the baseline RadioButton would have checked on arrival (the earlier behaviour, measured 2026-11-21).
            using (var plain = new RadioButton())
            {
                using var host = new Form();
                host.Controls.Add(plain);
                _ = host.Handle;
                Enter(plain);
                Assert.True(plain.Checked);
            }

            foreach (var radio in radios)
            {
                Enter(radio);   // Tab arrives on each in turn (every radio is a tab stop while nothing is chosen)
            }

            Assert.All(radios, r => Assert.False(r.Checked));
            Assert.All(form.Answers.Values, on => Assert.False(on));

            Space(radios[1]);   // an explicit choice with Space
            Assert.Equal([false, true, false], radios.Select(r => r.Checked).ToArray());

            Enter(radios[2]);   // now the group is answered: an arrow key moves the choice with the focus, as everywhere in Windows
            Assert.Equal([false, false, true], radios.Select(r => r.Checked).ToArray());
            Enter(radios[0]);
            Assert.Equal([true, false, false], radios.Select(r => r.Checked).ToArray());
            Assert.Equal(new Dictionary<string, bool> { ["a"] = true, ["b"] = false, ["c"] = false }, form.Answers);
        });
    }

    [Fact]
    public void The_options_of_a_group_are_siblings_in_option_order_so_the_native_arrow_keys_stay_inside_it()
    {
        InLanguage("en", () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(WizardJson.Page("x",
                WizardJson.Single("First?", WizardJson.Opt("a", "A1", "true"), WizardJson.Opt("b", "A2")),
                WizardJson.Single("Second?", WizardJson.Opt("c", "B1"), WizardJson.Opt("d", "B2"), WizardJson.Opt("e", "B3"))))));
            foreach (var (prompt, labels) in new[] { ("First?", new[] { "A1", "A2" }), ("Second?", new[] { "B1", "B2", "B3" }) })
            {
                var radios = Radios(form, Group(prompt));
                Assert.Equal(labels, radios.Select(r => r.Text).ToArray());
                Assert.Equal(Enumerable.Range(0, labels.Length), radios.Select(r => r.TabIndex));
                Assert.Single(radios.Select(r => r.Parent).Distinct());
                Assert.All(radios, r => Assert.True(r.AutoCheck));
            }

            // Choosing in one group never touches the other.
            Space(Radios(form, Group("Second?"))[2]);
            Assert.Equal([true, false], Radios(form, Group("First?")).Select(r => r.Checked).ToArray());
            Assert.Equal([false, false, true], Radios(form, Group("Second?")).Select(r => r.Checked).ToArray());
        });
    }

    [Fact]
    public void Enter_and_Esc_both_cancel_and_the_uninstall_button_is_never_the_default()
    {
        InLanguage("pl", () =>
        {
            using var form = Open(Wizard(WizardJson.WithDefault));
            var buttons = All(form).OfType<Button>().ToList();
            var cancel = Assert.Single(buttons, b => b.DialogResult == DialogResult.Cancel);
            var uninstall = Assert.Single(buttons, b => b.DialogResult != DialogResult.Cancel);

            Assert.Same(cancel, form.AcceptButton);
            Assert.Same(cancel, form.CancelButton);
            Assert.Equal(DialogResult.None, uninstall.DialogResult);
            Assert.Equal(Strings.PkgCancelName, cancel.AccessibleName);
            Assert.Equal(Strings.PkgWizardUninstallName, uninstall.AccessibleName);
        });
    }

    // ------------------------------------------------------------ final confirmation

    [Fact]
    public void Complete_answers_are_listed_for_a_last_confirmation_whose_refusal_returns_to_the_button()
    {
        InLanguage("pl", () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(WizardJson.Page("x",
                WizardJson.Single(Prompt, WizardJson.Opt("keep", "Zachowaj dane"), WizardJson.Opt("erase", "Usuń wszystkie dane")),
                WizardJson.Multi("Dodatki", WizardJson.Opt("cfg", "Usuń ustawienia", "true"), WizardJson.Opt("logs", "Usuń dzienniki"))))));
            Space(Radios(form, Group(Prompt))[1]);

            IReadOnlyList<string>? shown = null;
            string? title = null;
            string? message = null;
            var accept = false;
            form.UseConfirmation((_, t, m, lines) =>
            {
                (title, message, shown) = (t, m, lines);
                return accept;
            });

            Assert.False(form.Submit());
            Assert.NotEqual(DialogResult.OK, form.DialogResult);
            Assert.Equal(
                new[]
                {
                    $"{Prompt}: wybrano „Usuń wszystkie dane”",
                    "Dodatki – Usuń ustawienia: zaznaczone",
                    "Dodatki – Usuń dzienniki: niezaznaczone",
                },
                shown!.ToArray());
            Assert.Equal(Strings.PkgWizardConfirmTitle("Plex"), title);
            Assert.Contains("Enter i Esc anulują", message);
            Assert.Contains("trwałe usunięcie danych", message); // the answers may be irreversible
            Assert.Same(All(form).OfType<Button>().Single(b => b.DialogResult != DialogResult.Cancel), form.ActiveControl);   // back on "Odinstaluj", not elsewhere

            accept = true;
            Assert.True(form.Submit());
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    [Fact]
    public void A_refusal_keeps_what_was_chosen_and_moves_to_the_next_open_question_each_time()
    {
        InLanguage("en", () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(WizardJson.Page("x",
                WizardJson.Single("One?", WizardJson.Opt("a", "A1"), WizardJson.Opt("b", "A2")),
                WizardJson.Single("Two?", WizardJson.Opt("c", "B1"), WizardJson.Opt("d", "B2"))))));
            var asked = false;
            form.UseConfirmation((_, _, _, _) => asked = true);
            var one = Radios(form, Group("One?"));
            var two = Radios(form, Group("Two?"));

            Assert.False(form.Submit());
            Assert.Same(one[0], form.ActiveControl);
            Assert.Contains("One?", form.StatusText);
            Assert.Contains("Two?", form.StatusText);
            Assert.Equal(Strings.PkgWizardStatusMissing("One?; Two?"), form.StatusText);

            Space(one[1]);
            Assert.Equal(Strings.PkgWizardStatusPending(1), form.StatusText);   // the status follows the choices
            Assert.False(form.Submit());
            Assert.Same(two[0], form.ActiveControl);
            Assert.Equal([false, true], one.Select(r => r.Checked).ToArray());   // the answer given before the error is still there
            Assert.Equal(Strings.PkgWizardStatusMissing("Two?"), form.StatusText);
            Assert.False(asked);

            Space(two[0]);
            Assert.Equal(Strings.PkgWizardStatusReady, form.StatusText);
            Assert.True(form.Submit());
            Assert.True(asked);
        });
    }

    // ------------------------------------------------------------ what is shown is what is sent

    [Fact]
    public async Task The_request_equals_the_visible_choices_of_a_multi_step_wizard_option_for_option()
    {
        var json = WizardJson.Pages(
            WizardJson.Page("Data", """{"desc":"Read this."}""",
                WizardJson.Single("Data?", WizardJson.Opt("keep_data", "Keep the data", "true"), WizardJson.Opt("delete_data", "Delete the data"), WizardJson.Opt("archive", "Archive the data"))),
            WizardJson.Page("Extras",
                WizardJson.Multi("Extras", WizardJson.Opt("remove_config", "Remove settings"), WizardJson.Opt("remove_logs", "Remove logs", "true"), WizardJson.Opt("remove_cache", "Remove cache")),
                WizardJson.Single("Volume?", WizardJson.Opt("vol1", "Volume 1"), WizardJson.Opt("vol2", "Volume 2"))));
        var nas = new FakeNas();
        nas.Apis["SYNO.Core.Package"] = new FakeApi("entry.cgi", 1, 2, "JSON");
        nas.Apis["SYNO.Core.Package.Uninstallation"] = new FakeApi("entry.cgi", 1, 1, "JSON");
        nas.On("SYNO.Core.Package", "list", "{\"success\":true,\"data\":{\"packages\":[{\"id\":\"Plex\",\"additional\":{\"is_uninstall_pages\":true,\"uninstall_pages\":\"" + WizardJson.Enc(json) + "\"}}]}}");
        nas.On("SYNO.Core.Package.Uninstallation", "uninstall", """{"success":true}""");
        using var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        var service = new PackageService(transport);
        var package = PackageInfo.Parse(JsonDocument.Parse("""{"id":"Plex","additional":{"is_uninstall_pages":true,"dsm_apps":"A B"}}""").RootElement)!;

        var plan = await service.PrepareUninstallAsync(package);
        Strings.SetLanguage("en");
        try
        {
            (UninstallApproval Approval, Dictionary<string, bool> Visible) result = Sta.Run(() =>
            {
                using var form = Open(plan.Wizard!);
                Space(Radios(form, Group("Volume?"))[1]);                                // an explicit choice
                Space(Radios(form, Group("Data?"))[2]);                                  // moves the choice away from the DSM default
                ((CheckBox)All(form).Single(c => c is CheckBox { AccessibleName: "Remove settings" })).Checked = true;
                ((CheckBox)All(form).Single(c => c is CheckBox { AccessibleName: "Remove logs" })).Checked = false;   // unchecks a DSM default

                // The independent reading of the screen: every radio button and check box that is checked, by its text.
                var texts = All(form).Where(c => c is RadioButton { Checked: true } or CheckBox { Checked: true }).Select(c => c.Text).ToHashSet();
                var visible = plan.Wizard!.Fields.SelectMany(f => f.Options).ToDictionary(o => o.Key, o => texts.Contains(o.Label));
                Assert.Equal(visible, form.Answers);
                return (plan.Approve(form.Answers), visible);
            });

            await service.UninstallAsync(result.Approval);

            var request = Assert.Single(nas.For("SYNO.Core.Package.Uninstallation", "uninstall"));
            var sent = JsonSerializer.Deserialize<string>(request.Params["extra_values"])!;
            using var parsed = JsonDocument.Parse(sent);
            var pairs = parsed.RootElement.EnumerateObject().Select(p => (p.Name, p.Value.GetBoolean())).ToArray();
            Assert.Equal(result.Visible.Select(p => (p.Key, p.Value)).ToArray(), pairs);    // same keys, same values, same (wizard) order
            Assert.Equal(
                new[] { ("keep_data", false), ("delete_data", false), ("archive", true), ("remove_config", true), ("remove_logs", false), ("remove_cache", false), ("vol1", false), ("vol2", true) },
                pairs);
            Assert.Equal("\"A B\"", request.Params["dsm_apps"]);
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    [Fact]
    public void Text_with_an_ampersand_is_shown_and_named_as_it_is()
    {
        InLanguage("en", () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(WizardJson.Page("x", WizardJson.Single("Keep & archive?", WizardJson.Opt("a", "Data & settings"), WizardJson.Opt("b", "Nothing"))))));
            var group = All(form).OfType<GroupBox>().Single();
            Assert.Equal("Keep && archive?", group.Text);    // GroupBox has no UseMnemonic: '&' is doubled so it is not an access key
            Assert.Equal("Choice: Keep & archive?", group.AccessibleName);
            var radio = Radios(form, group.AccessibleName!)[0];
            Assert.Equal("Data & settings", radio.Text);
            Assert.False(radio.UseMnemonic);
            Assert.Equal("Data & settings", radio.AccessibleName);
        });
    }

    // ------------------------------------------------------------ accessibility names, order and read-only fields in both languages

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_control_is_named_in_the_chosen_language_with_a_logical_order_and_focusable_read_only_text(string language)
    {
        InLanguage(language, () =>
        {
            using var form = Open(Wizard(WizardJson.Pages(
                WizardJson.Page("Dane", """{"desc":"Uwaga: przeczytaj."}""", WizardJson.Single("Dane?", WizardJson.Opt("a", "Zachowaj"), WizardJson.Opt("b", "Usuń"))),
                WizardJson.Page("Dodatki", WizardJson.Multi("Dodatki", WizardJson.Opt("c", "Konfiguracja", "true"))))));

            Assert.Equal(Strings.PkgWizardTitle("Plex"), form.Text);
            foreach (var control in All(form).Where(c => c is Button or CheckBox or RadioButton or GroupBox || (c is TextBox)))
            {
                Assert.False(string.IsNullOrWhiteSpace(control.AccessibleName), $"{control.GetType().Name} '{control.Text}' has no accessible name");
                Assert.DoesNotContain('&', control.AccessibleName ?? string.Empty);
            }

            foreach (var box in All(form).OfType<TextBox>())
            {
                Assert.True(box.ReadOnly);
                Assert.True(box.Multiline);
                Assert.True(box.TabStop);
                Assert.Equal(ScrollBars.Vertical, box.ScrollBars);
            }

            Assert.All(All(form).OfType<Label>(), l => Assert.False(l.TabStop));

            // The status caption sits directly before the status box in the tab order, and the buttons come last.
            var footer = All(form).OfType<TableLayoutPanel>().Single(t => t.Controls.OfType<Button>().Any() || t.Controls.OfType<FlowLayoutPanel>().Any());
            var label = footer.Controls.OfType<Label>().Single();
            var status = footer.Controls.OfType<TextBox>().Single();
            Assert.Equal(Strings.PkgWizardStatusLabel, label.Text);
            Assert.True(label.UseMnemonic);
            Assert.Equal(label.TabIndex + 1, status.TabIndex);
            Assert.Equal(Strings.PkgWizardStatusName, status.AccessibleName);
            Assert.True(footer.Controls.OfType<FlowLayoutPanel>().Single().TabIndex > status.TabIndex);

            // Contiguous order inside the question list.
            var list = All(form).OfType<TableLayoutPanel>().First(t => t.Controls.OfType<GroupBox>().Any());
            Assert.Equal(Enumerable.Range(0, list.Controls.Count), list.Controls.Cast<Control>().Select(c => c.TabIndex).OrderBy(i => i));
        });
    }

    [Fact]
    public void The_interface_texts_of_the_wizard_exist_in_both_languages_and_name_the_alternative()
    {
        string[] Texts() =>
        [
            Strings.PkgWizardIntro, Strings.PkgWizardNoDefaultNote, Strings.PkgWizardAmbiguousDefaultNote, Strings.PkgWizardStatusLabel, Strings.PkgWizardStatusName,
            Strings.PkgWizardStatusReady, Strings.PkgWizardStatusPending(2), Strings.PkgWizardStatusMissing("Q"), Strings.PkgWizardConfirmTitle("P"), Strings.PkgWizardConfirmMessage("P"),
            Strings.PkgWizardConfirmListLabel, Strings.PkgWizardConfirmListName, Strings.PkgWizardSummaryChoice("Q", "L"), Strings.PkgWizardSummaryChoice("Q", null),
            Strings.PkgWizardSummaryCheck("Q", "L", true), Strings.PkgWizardSummaryCheck(null, "L", false),
            Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardUnsupported, "textfield")), Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardUnsupported)),
            Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardInconsistent, "k")), Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardInconsistent)),
            Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardIncomplete, "Q")), Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardIncomplete)),
            Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardUnreadable)), Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardCustomRender)),
        ];

        string[] pl, en;
        try
        {
            Strings.SetLanguage("pl");
            pl = Texts();
            Strings.SetLanguage("en");
            en = Texts();
        }
        finally
        {
            Strings.SetLanguage(null);
        }

        Assert.Equal(pl.Length, en.Length);
        for (var i = 0; i < pl.Length; i++)
        {
            Assert.False(string.IsNullOrWhiteSpace(pl[i]));
            Assert.NotEqual(pl[i], en[i]);
        }

        // The refusals tell the user where to go instead.
        foreach (var issue in new[] { PackageIssue.WizardUnreadable, PackageIssue.WizardCustomRender, PackageIssue.WizardUnsupported, PackageIssue.WizardInconsistent })
        {
            Strings.SetLanguage("pl");
            var polish = Strings.PkgIssue(new PackageCenterException(issue));
            Strings.SetLanguage("en");
            var english = Strings.PkgIssue(new PackageCenterException(issue));
            Strings.SetLanguage(null);
            Assert.Contains("Centrum pakietów DSM", polish);
            Assert.Contains("DSM Package Center", english);
        }

        Strings.SetLanguage("pl");
        try
        {
            Assert.Contains("„textfield”", Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardUnsupported, "textfield")));
            Assert.DoesNotContain("niebezpieczne metadane", Strings.PkgIssue(new PackageCenterException(PackageIssue.WizardIncomplete)));   // the install text of the default arm
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }
}
