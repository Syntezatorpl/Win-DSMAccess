using System.Reflection;
using DsmAccess.Core.Administration;
using DsmAccess.Core.DownloadStation;
using DsmAccess.Core.Session;
using DsmAccess.Tests.UiAutomation;

namespace DsmAccess.Tests;

/// <summary>
/// Honest results of the desktop tests. No test here touches a desktop or starts the program: they check the decision that skips
/// the UI Automation tests, that every desktop test goes through it (so a skip is reported as a skip, never as a pass), that desktop tests are serialized,
/// that a test run owns and removes only its own folder, and that the populated fixtures are readable by the program's own decoders.
/// </summary>
public sealed class UiTestGateTests
{
    private static Func<string, string?> Env(string? value) => name => name == UiTestGate.SkipVariable ? value : null;

    [Theory]
    [InlineData("1")]
    [InlineData(" 1 ")]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    public void The_skip_variable_skips_the_desktop_tests_and_says_so(string value)
    {
        var reason = UiTestGate.SkipReason(Env(value), userInteractive: true);

        Assert.NotNull(reason);
        Assert.Contains(UiTestGate.SkipVariable, reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("no")]
    public void Without_the_skip_variable_the_tests_run_on_an_interactive_desktop(string? value) =>
        Assert.Null(UiTestGate.SkipReason(Env(value), userInteractive: true));

    [Fact]
    public void A_session_without_an_interactive_desktop_skips_instead_of_failing_inside_the_test()
    {
        var reason = UiTestGate.SkipReason(Env(null), userInteractive: false);

        Assert.NotNull(reason);
        Assert.Contains("interactive", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_desktop_test_attribute_carries_exactly_the_decision_of_the_gate()
    {
        var attribute = new UiFactAttribute();

        Assert.Equal(UiTestGate.CurrentSkipReason(), attribute.Skip);
    }

    [Fact]
    public void The_standard_validation_environment_skips_every_desktop_test_at_discovery()
    {
        // Invoke-Validation.ps1 sets the variable as a second guard behind the Category!=UI filter; here its effect is checked on the decision itself.
        var reason = UiTestGate.SkipReason(Env("1"), userInteractive: true);

        Assert.NotNull(reason);
    }
}

/// <summary>Every desktop test goes through the gate, is serialized and owns no fixture of its own.</summary>
public sealed class UiTestStructureTests
{
    private static readonly Assembly Tests = typeof(UiTestStructureTests).Assembly;

    private static IReadOnlyList<Type> DesktopClasses() => [.. Tests.GetTypes().Where(IsDesktopClass).OrderBy(t => t.FullName, StringComparer.Ordinal)];

    private static bool IsDesktopClass(Type type) => type.GetCustomAttributesData().Any(IsUiTrait);

    private static bool IsUiTrait(CustomAttributeData data) =>
        data.AttributeType == typeof(TraitAttribute) && data.ConstructorArguments is [{ Value: "Category" }, { Value: "UI" }];

    private static IEnumerable<MethodInfo> TestMethods(Type type) =>
        type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes<FactAttribute>(inherit: true).Any());

    [Fact]
    public void The_desktop_tests_are_found_and_are_a_known_set()
    {
        var names = DesktopClasses().Select(t => t.Name).ToList();

        Assert.Equal(["AllModulesUiTests", "PopulatedModulesUiTests", "SignInFlowUiTests", "WindowsUiWalkthroughTests"], names);
    }

    [Fact]
    public void Every_desktop_test_method_uses_the_skippable_attribute_never_a_plain_fact_or_theory()
    {
        var plain = new List<string>();
        var count = 0;
        foreach (var type in DesktopClasses())
        {
            foreach (var method in TestMethods(type))
            {
                count++;
                var attributes = method.GetCustomAttributes<FactAttribute>(inherit: true).ToList();
                if (attributes.Any(a => a is TheoryAttribute) || attributes.Any(a => a.GetType() != typeof(UiFactAttribute)))
                {
                    plain.Add(type.Name + "." + method.Name);
                }
            }
        }

        Assert.True(count >= 7, $"expected the known desktop tests, found {count}");
        Assert.True(plain.Count == 0, "desktop tests that would return early instead of being skipped: " + string.Join(", ", plain));
    }

    [Fact]
    public void Desktop_tests_form_one_non_parallel_collection_and_no_other_class_joins_it()
    {
        var definition = typeof(UiAutomationCollection).GetCustomAttribute<CollectionDefinitionAttribute>();
        Assert.NotNull(definition);
        Assert.True(definition.DisableParallelization, "the desktop is one keyboard: nothing may run beside a desktop test");
        Assert.Equal("UiAutomation", UiAutomationCollection.Name);

        foreach (var type in DesktopClasses())
        {
            Assert.Equal(UiAutomationCollection.Name, CollectionOf(type));
        }

        var intruders = Tests.GetTypes().Where(t => !IsDesktopClass(t) && CollectionOf(t) == UiAutomationCollection.Name).Select(t => t.Name).ToList();
        Assert.Empty(intruders);
    }

    private static string? CollectionOf(Type type) =>
        type.GetCustomAttributesData().Where(d => d.AttributeType == typeof(CollectionAttribute)).Select(d => d.ConstructorArguments[0].Value as string).FirstOrDefault();

    [Fact]
    public void A_desktop_test_class_starts_nothing_before_the_framework_decides_to_skip_it()
    {
        // The skip is decided at discovery. What must also hold: no constructor, no class fixture and no collection fixture can start the program, the mock
        // or any input before a test body runs (that would run even for a skipped test).
        foreach (var type in DesktopClasses())
        {
            var constructors = type.GetConstructors();
            Assert.Single(constructors);
            Assert.All(constructors[0].GetParameters(), p => Assert.Equal("ITestOutputHelper", p.ParameterType.Name));
            Assert.Empty(type.GetInterfaces().Where(i => i.Name.StartsWith("IClassFixture", StringComparison.Ordinal) || i.Name == "IDisposable" || i.Name == "IAsyncLifetime"));
        }

        Assert.Empty(typeof(UiAutomationCollection).GetInterfaces());
        Assert.Empty(typeof(UiAutomationCollection).GetConstructors().SelectMany(c => c.GetParameters()));
    }

    [Fact]
    public void The_driver_has_no_helper_that_reads_the_value_of_every_edit_control()
    {
        var driver = typeof(UiaDriver);

        Assert.Null(driver.GetMethod("DumpEditValues"));
        Assert.NotNull(driver.GetMethod(nameof(UiaDriver.DescribeEdits)));
        Assert.NotNull(driver.GetMethod(nameof(UiaDriver.LeakProbes)));
    }
}

/// <summary>A run owns and removes exactly its own temporary settings folder (clean up only owned fixtures).</summary>
public sealed class OwnedFolderTests : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), "dsmaccess-test-" + Guid.NewGuid().ToString("N"));

    public OwnedFolderTests() => Directory.CreateDirectory(_parent);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_parent, recursive: true);
        }
        catch (IOException)
        {
            // a leftover temp folder is harmless
        }
    }

    [Fact]
    public void A_created_folder_is_owned_holds_the_settings_and_is_deleted()
    {
        var folder = OwnedFolder.Create(_parent);
        folder.WriteSettings("pl");

        Assert.True(folder.IsOwned());
        Assert.StartsWith(_parent, folder.Path, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(OwnedFolder.Prefix, Path.GetFileName(folder.Path), StringComparison.Ordinal);
        // The check for updates at start is off: the started program never asks GitHub and no update window covers the tested one.
        Assert.Equal("{ \"uiLanguage\": \"pl\", \"checkForUpdatesAtStartup\": false }", File.ReadAllText(Path.Combine(folder.Path, "DSMAccess", "settings.json")));

        Assert.True(folder.Delete());
        Assert.False(Directory.Exists(folder.Path));
        Assert.False(folder.IsOwned());
        Assert.False(folder.Delete());
    }

    [Fact]
    public void A_folder_whose_marker_changed_or_vanished_is_not_deleted_because_it_is_no_longer_known_to_be_ours()
    {
        var changed = OwnedFolder.Create(_parent);
        File.WriteAllText(Path.Combine(changed.Path, OwnedFolder.MarkerName), "someone else");
        File.WriteAllText(Path.Combine(changed.Path, "important.txt"), "keep");

        Assert.False(changed.IsOwned());
        Assert.False(changed.Delete());
        Assert.True(File.Exists(Path.Combine(changed.Path, "important.txt")));

        var unmarked = OwnedFolder.Create(_parent);
        File.Delete(Path.Combine(unmarked.Path, OwnedFolder.MarkerName));

        Assert.False(unmarked.Delete());
        Assert.True(Directory.Exists(unmarked.Path));
    }

    [Fact]
    public void Two_folders_never_delete_each_other()
    {
        var first = OwnedFolder.Create(_parent);
        var second = OwnedFolder.Create(_parent);

        Assert.NotEqual(first.Path, second.Path);
        Assert.True(first.Delete());
        Assert.True(Directory.Exists(second.Path));
        Assert.True(second.Delete());
    }

    [Fact]
    public void The_started_program_gets_its_own_settings_folder_and_an_in_memory_secret_store_and_nothing_else_changes()
    {
        var environment = UiTestSession.LaunchEnvironment(@"C:\temp\dsmaccess-ui-x");

        Assert.Equal(2, environment.Count);
        Assert.Equal(@"C:\temp\dsmaccess-ui-x", environment["APPDATA"]);
        Assert.Equal("memory", environment["DSMACCESS_SECRET_STORE"]);
        Assert.Equal(SecretStoreChoice.EnvironmentVariable, UiTestSession.SecretStoreVariable);
    }
}

/// <summary>The program's secret store is Credential Manager unless a test that starts it asks for memory; nothing else is accepted.</summary>
public sealed class SecretStoreChoiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("credential-manager")]
    [InlineData("Credential-Manager")]
    public void By_default_and_on_request_the_store_is_windows_credential_manager(string? value) =>
        Assert.IsType<CredentialManagerSecretStore>(SecretStoreChoice.Create(value));

    [Theory]
    [InlineData("memory")]
    [InlineData(" MEMORY ")]
    public void A_test_can_ask_for_memory_only_and_every_call_gets_a_store_of_its_own(string value)
    {
        var first = SecretStoreChoice.Create(value);
        var second = SecretStoreChoice.Create(value);

        Assert.IsType<InMemorySecretStore>(first);
        Assert.NotSame(first, second);
        Assert.True(first.Write("svc", "key", "value").Succeeded);
        Assert.True(second.Read("svc", "key").IsMissing);
    }

    [Theory]
    [InlineData("memry")]
    [InlineData("file")]
    [InlineData("1")]
    public void Anything_else_is_refused_instead_of_falling_back_to_the_real_store_and_never_repeats_the_value(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SecretStoreChoice.Create(value));

        Assert.DoesNotContain("\"" + value + "\"", ex.Message);
        Assert.Contains(SecretStoreChoice.EnvironmentVariable, ex.Message);
    }
}

/// <summary>
/// The populated fixtures must be readable by the program's own decoders, otherwise a desktop run would show an error box instead of rows. Checked here
/// with the real services against the fixture JSON, and once through the real loopback mock, without a desktop.
/// </summary>
public sealed class PopulatedFixtureTests
{
    [Fact]
    public async Task The_download_list_decodes_into_three_downloads_with_the_states_the_ui_test_expects()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.DownloadStation.Task");
        nas.On("SYNO.DownloadStation.Task", "list", PopulatedMockData.DownloadList());

        var tasks = await new DownloadStationService(transport).ListAsync();

        Assert.Equal(["dbid_1", "dbid_2", "dbid_3"], tasks.Select(t => t.Id));
        Assert.Equal(["ubuntu-24.04.iso", "raport-2026.pdf", "zdjecia.zip"], tasks.Select(t => t.Title));
        Assert.True(tasks[0].CanPause && !tasks[0].CanResume);
        Assert.True(!tasks[1].CanPause && tasks[1].CanResume);                       // the paused one: the test selects it
        Assert.True(!tasks[2].CanPause && !tasks[2].CanResume);
        Assert.Equal(0.25, tasks[0].Progress);
        Assert.Equal(1.0, tasks[2].Progress);
        Assert.Equal("dokumenty", tasks[1].Destination);
    }

    [Fact]
    public async Task The_account_group_and_policy_answers_decode_with_the_rules_the_form_shows()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.User", "SYNO.Core.Group", "SYNO.Core.User.PasswordPolicy");
        nas.On("SYNO.Core.User", "list", PopulatedMockData.UserList());
        nas.On("SYNO.Core.Group", "list", PopulatedMockData.GroupList());
        nas.On("SYNO.Core.User.PasswordPolicy", "get", PopulatedMockData.PasswordPolicy());
        var service = new AdministrationService(transport);

        var users = await service.ListUsersAsync();
        var groups = await service.ListGroupsAsync(includeMembers: false);
        var reading = await service.ReadPasswordPolicyAsync();

        Assert.Equal(["admin", "anna", "jan"], users.Select(u => u.Name));
        Assert.True(users[0].IsProtected && users[0].IsAdministrator);
        Assert.True(users[2].IsDisabled && !users[1].IsDisabled);
        Assert.Equal(["administrators", "ksiegowosc", "users"], groups.Select(g => g.Name));
        Assert.NotNull(reading.Policy);
        Assert.Equal(10, reading.Policy.MinimumLength);
        Assert.True(reading.Policy.MixedCase && reading.Policy.Numeric && reading.Policy.Special && reading.Policy.ExcludeUsername);
        Assert.True(reading.Policy.CanGenerate);
    }

    [Fact]
    public async Task The_loopback_mock_answers_the_populated_screens_and_advertises_what_they_call_while_the_plain_mock_stays_empty()
    {
        using var populated = new MockDsmServer(allModules: true, populated: new PopulatedMockData());
        using var plain = new MockDsmServer(allModules: true);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        var info = await http.GetStringAsync(populated.Address + "/webapi/entry.cgi?api=SYNO.API.Info&version=1&method=query&query=all");
        var list = await http.GetStringAsync(populated.Address + "/webapi/entry.cgi?api=SYNO.DownloadStation.Task&version=3&method=list");
        var plainList = await http.GetStringAsync(plain.Address + "/webapi/entry.cgi?api=SYNO.DownloadStation.Task&version=3&method=list");
        var plainInfo = await http.GetStringAsync(plain.Address + "/webapi/entry.cgi?api=SYNO.API.Info&version=1&method=query&query=all");

        foreach (var api in PopulatedMockData.ExtraApis)
        {
            Assert.Contains(api, info);
            Assert.DoesNotContain(api, plainInfo);
        }

        Assert.Equal(PopulatedMockData.DownloadList(), list);
        Assert.Equal("""{"success":true,"data":{}}""", plainList);
        Assert.Equal(2, populated.Calls.Count);
        Assert.Equal(["SYNO.API.Info/query", "SYNO.DownloadStation.Task/list"], populated.Calls.Select(c => c.Api + "/" + c.Method));
    }

    [Fact]
    public void A_recorded_call_names_its_parameters_and_never_prints_a_value()
    {
        var call = new MockCall("SYNO.API.Auth", "login", new Dictionary<string, string> { ["passwd"] = "SENTINEL-call-pass", ["otp_code"] = "SENTINEL-call-otp", ["account"] = "tester" });

        var text = call.ToString();

        Assert.DoesNotContain("SENTINEL", text);
        Assert.DoesNotContain("tester", text);
        Assert.Contains("passwd", text);
        Assert.Contains("otp_code", text);
    }
}
