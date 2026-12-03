using System.Text.Json;
using System.Windows.Forms;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Reads the installation step of the compound requests a fake NAS received.</summary>
internal static class Compound
{
    public static List<JsonElement> InstallSteps(FakeNas nas) =>
        nas.For("SYNO.Entry.Request", "request").Select(r => JsonDocument.Parse(r.Params["compound"]).RootElement[1].Clone()).ToList();

    public static bool CheckCodesign(JsonElement step) => step.GetProperty("check_codesign").GetBoolean();

    public static bool Force(JsonElement step) => step.GetProperty("force").GetBoolean();

    public static string Refused(int code) =>
        PlanRig.Envelope("""{"has_fail":true,"result":[{"success":true},{"success":false,"error":{"code":""" + code.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}]}");
}

/// <summary>
/// The signature policy of catalog installations. Official, signed community (DSM accepts with the check
/// requested), unsigned community (DSM refuses with the check requested), the separate waiver, failed verification, metadata mismatch,
/// cancellation and retry. Every test drives the real <see cref="PackageService"/> against a recording fake NAS.
/// </summary>
public sealed class PackageSignaturePolicyTests
{
    private static PlanRig OneStep(params string[] compoundAnswers) =>
        new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "1.0"))
            .Compound(compoundAnswers.Length == 0 ? [PlanRig.CompoundOk] : compoundAnswers);

    [Fact]
    public async Task An_official_package_is_installed_with_the_check_requested_and_the_measured_force()
    {
        using var rig = OneStep();
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        Assert.False(plan.CanWaiveSignatureCheck);
        Assert.Empty(plan.WaivableSteps);
        Assert.Throws<InvalidOperationException>(() => plan.WaiveSignatureCheck());
        await rig.Service.ExecutePlanAsync(plan.Approve(true));

        var step = Assert.Single(Compound.InstallSteps(rig.Nas));
        Assert.True(Compound.CheckCodesign(step));
        Assert.True(Compound.Force(step));
        Assert.Equal("true", Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "install")).Params["is_syno"]);
    }

    [Fact]
    public async Task A_community_package_that_DSM_accepts_with_the_check_is_installed_without_any_waiver()
    {
        // "Signed community": DSM answers the installation with the check requested; no consent was asked or needed.
        using var rig = OneStep();
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var approval = plan.Approve(true);

        await rig.Service.ExecutePlanAsync(approval);

        Assert.Null(approval.SignatureWaiver);
        Assert.Equal(SignatureCheck.Requested, approval.SignatureCheckFor(plan.Target));
        var step = Assert.Single(Compound.InstallSteps(rig.Nas));
        Assert.True(Compound.CheckCodesign(step));
        Assert.True(Compound.Force(step));
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Fact]
    public async Task A_refused_verification_is_reported_once_and_never_repeated_without_the_check()
    {
        // "Unsigned community": DSM refuses the installation step while the check is requested. Nothing is retried, no flag is relaxed.
        using var rig = OneStep(Compound.Refused(4501));
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var approval = plan.Approve(true);

        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.ExecutePlanAsync(approval));

        Assert.True(ex.RefusedByInstallation);
        Assert.Equal(PackageStepState.NotInstalled, ex.InterruptedState);
        Assert.Equal(4501, Assert.IsType<DsmException>(ex.InnerException).Code);
        var step = Assert.Single(Compound.InstallSteps(rig.Nas));       // single attempt, no automatic bypass
        Assert.True(Compound.CheckCodesign(step));
        Assert.True(Compound.Force(step));
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "install"));
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "delete")); // the verified own file, after an answer that proves the end
        Assert.True(SignatureOutcome.MayBeSignatureRefusal(approval, ex));
    }

    [Fact]
    public async Task A_retry_with_a_separate_waiver_skips_the_check_only_for_the_named_community_steps()
    {
        using var rig = new PlanRig().Catalog(PlanRig.Pkg("dep"), PlanRig.Pkg("app", source: "others"))
            .Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "1.0"), PlanRig.Meta("app", "1.0"))
            .Compound(PlanRig.CompoundOk, Compound.Refused(4501), PlanRig.CompoundOk);
        var attempt = 1;
        rig.Nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "get_queue", _ => FakeNas.Json(PlanRig.Envelope(
            attempt == 1 ? """{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""" : """{"queue":[{"pkg":"app"}]}""")));
        rig.Nas.OnFunc("SYNO.Core.Package", "list", _ => FakeNas.Json(PlanRig.Envelope(
            attempt == 1 ? """{"packages":[]}""" : "{\"packages\":[" + PlanRig.Installed("dep", "1.0") + "]}")));

        // First attempt, check requested everywhere: the community target is refused.
        var first = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.ExecutePlanAsync(first.Approve(true)));

        // The user starts again and gives the separate consent for this new plan (the dependency is installed now).
        attempt = 2;
        var second = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var waiver = second.WaiveSignatureCheck();
        await rig.Service.ExecutePlanAsync(second.Approve(true, waiver));

        var steps = Compound.InstallSteps(rig.Nas);
        Assert.Equal([true, true, false], steps.Select(Compound.CheckCodesign).ToArray());
        Assert.All(steps, s => Assert.True(Compound.Force(s)));
        Assert.Same(second.Target, Assert.Single(waiver.Steps));
    }

    [Fact]
    public async Task A_waiver_covers_community_steps_and_never_a_synology_step_of_the_same_plan()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages()
            .Catalog(PlanRig.Pkg("dep"), PlanRig.Pkg("app", source: "others"))
            .Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var waiver = plan.WaiveSignatureCheck();
        var approval = plan.Approve(true, waiver);

        await rig.Service.ExecutePlanAsync(approval);

        Assert.Equal(["app"], waiver.Steps.Select(s => s.PackageId).ToArray());
        Assert.Equal(SignatureCheck.Requested, approval.SignatureCheckFor(plan.Steps[0]));
        Assert.Equal(SignatureCheck.Waived, approval.SignatureCheckFor(plan.Target));
        Assert.Equal([true, false], Compound.InstallSteps(rig.Nas).Select(Compound.CheckCodesign).ToArray());
    }

    [Fact]
    public async Task A_waiver_belongs_to_one_plan_and_one_run_and_is_never_remembered()
    {
        using var rig = OneStep();
        var planA = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var planB = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var waiverA = planA.WaiveSignatureCheck();

        Assert.Throws<ArgumentException>(() => planB.Approve(true, waiverA));      // another plan, even of the same package and version
        var withWaiver = planA.Approve(true, waiverA);
        await rig.Service.ExecutePlanAsync(withWaiver);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Service.ExecutePlanAsync(planA.Approve(true, waiverA)));   // consent used
        await rig.Service.ExecutePlanAsync(planA.Approve(true));       // the same plan approved again without the waiver: check requested
        await rig.Service.ExecutePlanAsync(planB.Approve(true));       // a plan made later: check requested, nothing carried over

        Assert.Equal([false, true, true], Compound.InstallSteps(rig.Nas).Select(Compound.CheckCodesign).ToArray());
    }

    [Fact]
    public async Task A_waived_step_whose_prepared_file_is_not_the_approved_version_is_neither_installed_nor_deleted()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "0.9")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));

        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.ExecutePlanAsync(plan.Approve(true, plan.WaiveSignatureCheck())));

        Assert.Equal(PackageIssue.DownloadMismatch, Assert.IsType<PackageCenterException>(ex.InnerException).Issue);
        Assert.False(ex.RefusedByInstallation);
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));      // check_codesign=false was never sent
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Fact]
    public async Task A_cancellation_before_the_installation_step_sends_no_request_without_the_check()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages();
        using var cts = new CancellationTokenSource();
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "status", _ =>
        {
            cts.Cancel(); // the user stops tracking while DSM downloads the package
            return FakeNas.Json(PlanRig.Envelope("""{"finished":false}"""));
        });
        rig.Pipeline(PlanRig.Meta("app", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => rig.Service.ExecutePlanAsync(plan.Approve(true, plan.WaiveSignatureCheck()), null, cts.Token));

        Assert.True(DsmException.IsCancellation(ex));
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
    }

    [Fact]
    public async Task A_refusal_before_the_installation_step_is_not_read_as_a_possible_signature_refusal()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages();
        rig.Nas.On("SYNO.Core.Package.Installation", "check", """{"success":true}""");
        rig.Nas.On("SYNO.Core.Package.Installation", "install", """{"success":false,"error":{"code":4502}}""");
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var approval = plan.Approve(true);

        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.ExecutePlanAsync(approval));

        Assert.False(ex.RefusedByInstallation);
        Assert.False(SignatureOutcome.MayBeSignatureRefusal(approval, ex));
    }

    [Fact]
    public async Task An_official_refusal_and_a_refusal_after_a_waiver_are_not_read_as_possible_signature_refusals()
    {
        using var official = OneStep(Compound.Refused(4501));
        var officialApproval = (await official.Service.PlanInstallationAsync(PlanRig.Entry("app"))).Approve(true);
        var officialError = await Assert.ThrowsAsync<PackagePlanException>(() => official.Service.ExecutePlanAsync(officialApproval));
        Assert.False(SignatureOutcome.MayBeSignatureRefusal(officialApproval, officialError));

        using var waived = OneStep(Compound.Refused(4501));
        var plan = await waived.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var waivedApproval = plan.Approve(true, plan.WaiveSignatureCheck());
        var waivedError = await Assert.ThrowsAsync<PackagePlanException>(() => waived.Service.ExecutePlanAsync(waivedApproval));
        Assert.True(waivedError.RefusedByInstallation);
        Assert.False(SignatureOutcome.MayBeSignatureRefusal(waivedApproval, waivedError));
    }

    [Fact]
    public async Task Update_all_requests_the_check_for_every_package()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages(PlanRig.Installed("app", "1.0"))
            .Pipeline(PlanRig.Meta("app", "2.0", "installed")).Compound(PlanRig.CompoundOk);

        var result = await rig.Service.UpdateEachAsync([PlanRig.Entry("app", "2.0")]);

        Assert.Equal(1, result.UpdatedCount);
        Assert.True(Compound.CheckCodesign(Assert.Single(Compound.InstallSteps(rig.Nas))));
    }
}

/// <summary>The signature policy of manual SPK installations (upload, separate waiver after DSM read the file, cleanup rule).</summary>
public sealed class ManualSignaturePolicyTests
{
    private static string TempSpk(string name = "app.spk")
    {
        var path = Path.Combine(TestPaths.NewTempDirectory(), name);
        File.WriteAllText(path, "spk-bytes");
        return path;
    }

    private const string Uploaded = """{"task_id":"up1","id":"Manual","name":"Manual App","version":"2.1-3","status":"non_installed"}""";

    /// <summary>Upload, feasibility, compound (unless <paramref name="routeCompound"/> is false: the test adds its own) and clean routes.</summary>
    private static PlanRig Rig(string upload = Uploaded, string? compound = null, string feasibility = """{"success":true}""", bool routeCompound = true)
    {
        var rig = new PlanRig();
        rig.Nas.On("SYNO.Core.Package.Installation", "upload", PlanRig.Envelope(upload));
        rig.Nas.On("SYNO.Core.Package", "feasibility_check", feasibility);
        if (routeCompound)
        {
            rig.Compound(compound ?? PlanRig.CompoundOk);
        }

        rig.Nas.On("SYNO.Core.Package.Installation", "clean", """{"success":true}""");
        return rig;
    }

    private static string[] Methods(PlanRig rig) => rig.Nas.Requests.Where(r => r.Api != "SYNO.API.Info").Select(r => r.ApiMethod).ToArray();

    [Fact]
    public async Task A_manual_spk_is_installed_with_the_check_requested_and_the_measured_force_by_default()
    {
        using var rig = Rig();

        Assert.Equal("Manual App", await rig.Service.InstallManualAsync(TempSpk()));

        var step = Assert.Single(Compound.InstallSteps(rig.Nas));
        Assert.True(Compound.CheckCodesign(step));
        Assert.False(Compound.Force(step));
        Assert.Equal("up1", step.GetProperty("task_id").GetString());
        Assert.Equal(["upload", "feasibility_check", "request", "clean"], Methods(rig));
    }

    [Fact]
    public async Task An_upload_installs_nothing_until_it_is_approved_and_the_waiver_names_what_DSM_read()
    {
        using var rig = Rig();
        var path = TempSpk("third-party.spk");

        var plan = await rig.Service.UploadManualAsync(path);

        Assert.Equal(["upload"], Methods(rig));
        Assert.Equal(("Manual", "Manual App", "2.1-3", "third-party.spk", Path.GetFullPath(path), 9L), (plan.PackageId, plan.DisplayName, plan.Version, plan.FileName, plan.FilePath, plan.FileSize));
        Assert.False(plan.ReplacesInstalled);
        Assert.True(plan.CanWaiveSignatureCheck);

        var approval = plan.Approve(plan.WaiveSignatureCheck());
        Assert.Equal(SignatureCheck.Waived, approval.Signature);
        await rig.Service.InstallUploadedAsync(approval);

        var step = Assert.Single(Compound.InstallSteps(rig.Nas));
        Assert.False(Compound.CheckCodesign(step));
        Assert.False(Compound.Force(step));          // force is the measured value of this path, whatever the signature policy
        Assert.Equal(["upload", "feasibility_check", "request", "clean"], Methods(rig));
    }

    [Fact]
    public async Task A_file_DSM_reports_without_a_version_cannot_be_waived_and_is_removed_when_discarded()
    {
        using var rig = Rig("""{"task_id":"up1","id":"Manual","name":"Manual App","status":"non_installed"}""");
        var plan = await rig.Service.UploadManualAsync(TempSpk());

        Assert.False(plan.CanWaiveSignatureCheck);
        var ex = Assert.Throws<PackageCenterException>(() => plan.WaiveSignatureCheck());
        Assert.Equal(PackageIssue.SignatureWaiverUnidentified, ex.Issue);
        Assert.Equal("Manual App", ex.Subject);
        Assert.True(await rig.Service.DiscardUploadAsync(plan));

        Assert.Equal(["upload", "clean"], Methods(rig));
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
    }

    [Fact]
    public async Task A_declined_consent_removes_the_upload_once_and_the_plan_cannot_be_installed_afterwards()
    {
        using var rig = Rig();
        var plan = await rig.Service.UploadManualAsync(TempSpk());

        Assert.True(await rig.Service.DiscardUploadAsync(plan));
        Assert.False(await rig.Service.DiscardUploadAsync(plan));
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Service.InstallUploadedAsync(plan.Approve()));

        Assert.Equal(["upload", "clean"], Methods(rig));
    }

    [Fact]
    public async Task A_refused_verification_of_a_manual_spk_ends_once_and_its_upload_is_removed()
    {
        using var rig = Rig(compound: Compound.Refused(4501));
        var plan = await rig.Service.UploadManualAsync(TempSpk());
        var approval = plan.Approve();

        var ex = await Assert.ThrowsAsync<DsmException>(() => rig.Service.InstallUploadedAsync(approval));

        Assert.Equal(4501, ex.Code);
        Assert.True(Compound.CheckCodesign(Assert.Single(Compound.InstallSteps(rig.Nas))));   // single attempt, no bypass
        Assert.Equal(["upload", "feasibility_check", "request", "clean"], Methods(rig));
        Assert.True(SignatureOutcome.MayBeSignatureRefusal(approval, ex));
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Service.InstallUploadedAsync(plan.Approve(plan.WaiveSignatureCheck())));
        Assert.Single(rig.Calls("SYNO.Entry.Request", "request"));     // a retry needs a new upload and a new consent
    }

    [Fact]
    public async Task A_refused_feasibility_check_is_not_read_as_a_possible_signature_refusal_and_the_upload_is_removed()
    {
        using var rig = Rig(feasibility: """{"success":false,"error":{"code":4520}}""");
        var plan = await rig.Service.UploadManualAsync(TempSpk());
        var approval = plan.Approve();

        var ex = await Assert.ThrowsAsync<DsmException>(() => rig.Service.InstallUploadedAsync(approval));

        Assert.False(SignatureOutcome.MayBeSignatureRefusal(approval, ex));
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "clean"));
    }

    [Theory]
    [InlineData("""{"has_fail":false,"result":[{"success":true}]}""")]
    [InlineData("""{"result":[{"success":true},{"success":"maybe"},{"success":true}]}""")]
    public async Task A_manual_installation_whose_outcome_is_unknown_keeps_its_upload(string answer)
    {
        using var rig = Rig(compound: PlanRig.Envelope(answer));

        await Assert.ThrowsAsync<DsmException>(() => rig.Service.InstallManualAsync(TempSpk()));

        Assert.Single(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "clean"));
    }

    [Fact]
    public async Task A_manual_installation_cancelled_after_it_was_sent_keeps_its_upload()
    {
        using var rig = Rig(routeCompound: false);
        rig.Nas.OnAsync("SYNO.Entry.Request", "request", async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return FakeNas.Json("{}");
        });
        using var cts = new CancellationTokenSource();
        var plan = await rig.Service.UploadManualAsync(TempSpk());

        var run = rig.Service.InstallUploadedAsync(plan.Approve(plan.WaiveSignatureCheck()), cts.Token);
        await PlanRig.WaitUntil(() => rig.Calls("SYNO.Entry.Request", "request").Count == 1);
        cts.Cancel();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => run);

        Assert.True(DsmException.IsCancellation(ex));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "clean"));
    }

    [Fact]
    public async Task A_wizard_package_is_refused_and_removed_before_any_consent()
    {
        using var rig = Rig("""{"task_id":"up1","id":"W","name":"Wizard Package","version":"1.0","licence":{"title":"Terms"}}""");

        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => rig.Service.UploadManualAsync(TempSpk()));

        Assert.Equal(PackageIssue.RequiresDsmWizard, ex.Issue);
        Assert.Equal(["upload", "clean"], Methods(rig));
    }

    [Fact]
    public async Task A_waiver_belongs_to_its_upload_and_an_upload_runs_only_on_its_NAS()
    {
        using var rig = Rig();
        var first = await rig.Service.UploadManualAsync(TempSpk());
        var second = await rig.Service.UploadManualAsync(TempSpk());
        using var other = new PlanRig();

        Assert.Throws<ArgumentException>(() => second.Approve(first.WaiveSignatureCheck()));
        await Assert.ThrowsAsync<ArgumentException>(() => other.Service.InstallUploadedAsync(first.Approve()));
        await Assert.ThrowsAsync<ArgumentException>(() => other.Service.DiscardUploadAsync(first));
        Assert.Empty(other.Nas.Requests);
    }
}

/// <summary>What the confirmations show (plan line, waiver, manual), which button is the default, and the texts in Polish and English.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class PackageSignatureTextTests
{
    private static T InLanguage<T>(string code, Func<T> work)
    {
        try
        {
            Strings.SetLanguage(code);
            return work();
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    private static async Task<PackageInstallPlan> CommunityPlan(PlanRig rig) =>
        await rig.Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages()
            .Catalog(PlanRig.Pkg("dep"), PlanRig.Pkg("app", "3.2-1", source: "others"))
            .Service.PlanInstallationAsync(PlanRig.Entry("app", "3.2-1", source: "others"));

    [Fact]
    public async Task Every_plan_line_names_the_signature_policy_its_request_carries()
    {
        using var rig = new PlanRig();
        var plan = await CommunityPlan(rig);
        rig.Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "3.2-1")).Compound(PlanRig.CompoundOk);
        var waiver = plan.WaiveSignatureCheck();
        var approval = plan.Approve(true, waiver);
        var polish = InLanguage("pl", () => plan.Steps.Select(s => Strings.PkgPlanLine(s, approval.SignatureCheckFor(s))).ToList());
        var english = InLanguage("en", () => plan.Steps.Select(s => Strings.PkgPlanLine(s, approval.SignatureCheckFor(s))).ToList());

        await rig.Service.ExecutePlanAsync(approval);

        var sent = Compound.InstallSteps(rig.Nas).Select(Compound.CheckCodesign).ToList();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            Assert.EndsWith(sent[i] ? "kontrola podpisu kodu przez DSM: żądana" : "pominięta za Twoją zgodą, tylko dla tej operacji", polish[i]);
            Assert.EndsWith(sent[i] ? "DSM code-signature check: requested" : "skipped with your consent, for this operation only", english[i]);
        }

        Assert.Equal([true, false], sent.ToArray());
        Assert.Equal(InLanguage("pl", () => Strings.PkgPlanLine(plan.Target, SignatureCheck.Requested)), InLanguage("pl", () => Strings.PkgPlanLine(plan.Target)));
    }

    [Fact]
    public async Task The_plan_dialog_offers_the_waiver_last_and_never_as_the_default()
    {
        using var rig = new PlanRig();
        var plan = await CommunityPlan(rig);
        using var official = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages();
        var officialPlan = await official.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        InLanguage("pl", () => Sta.Run(() =>
        {
            var spec = PackagePrompts.ForPlan(plan, "app name", out var waiverChoice);
            Assert.Equal(["&Zainstaluj i uruchom", "Zainstaluj &bez uruchamiania", "Pomiń &weryfikację podpisu…"], spec.Actions);
            Assert.Equal(2, waiverChoice);
            Assert.False(spec.CancelIsDefault);
            Assert.Contains("osobnego potwierdzenia", spec.Message);
            Assert.All(spec.ListItems!, line => Assert.EndsWith("kontrola podpisu kodu przez DSM: żądana", line));
            using var dialog = ConfirmDialog.Create(spec);
            var buttons = Buttons(dialog);
            Assert.Same(buttons[0], dialog.AcceptButton);          // Enter keeps the check
            Assert.Equal("Pomiń weryfikację podpisu…", buttons[2].AccessibleName);
            Assert.NotSame(buttons[2], dialog.AcceptButton);

            var officialSpec = PackagePrompts.ForPlan(officialPlan, "app name", out var none);
            Assert.Equal(-1, none);
            Assert.DoesNotContain(officialSpec.Actions, a => a.Contains("podpisu", StringComparison.Ordinal));
            return 0;
        }));

        Assert.Equal(SignatureCheck.Requested, PackagePrompts.ApprovalFor(plan, 0, null).SignatureCheckFor(plan.Target));
        Assert.False(PackagePrompts.ApprovalFor(plan, 1, null).RunsAfterInstall);
    }

    [Fact]
    public async Task The_waiver_dialog_names_each_package_the_source_the_file_and_the_skipped_control_and_cancel_is_the_default()
    {
        using var rig = new PlanRig();
        var plan = await CommunityPlan(rig);
        var waiver = plan.WaiveSignatureCheck();

        foreach (var code in new[] { "pl", "en" })
        {
            InLanguage(code, () => Sta.Run(() =>
            {
                var spec = PackagePrompts.ForCatalogWaiver(waiver);
                Assert.True(spec.CancelIsDefault);
                var line = Assert.Single(spec.ListItems!);
                foreach (var part in new[] { "app name", "3.2-1", "(identyfikator app)", PlanRig.Link("app", "3.2-1", "others"), PlanRig.Md5 })
                {
                    Assert.Contains(code == "en" ? part.Replace("identyfikator", "identifier", StringComparison.Ordinal) : part, line);
                }

                Assert.EndsWith(code == "pl" ? "bez kontroli podpisu kodu" : "without the code-signature check", line); // the skipped control
                Assert.Contains(code == "pl" ? "nie potwierdza autentyczności" : "does not confirm authenticity", line);
                Assert.Contains(code == "pl" ? "nie jest dowodem autentyczności" : "is not proof of authenticity", spec.Message);
                Assert.Contains(code == "pl" ? "Pakiety Synology z planu są nadal sprawdzane" : "Synology packages of the plan are still checked", spec.Message);
                Assert.Contains(code == "pl" ? "tylko tej jednej operacji" : "this one operation", spec.Message);
                Assert.Contains(code == "pl" ? "nie jest zapamiętywana" : "is not remembered", spec.Message);
                Assert.Contains(code == "pl" ? "Enter i Esc anulują" : "Enter and Esc cancel", spec.Message);
                using var dialog = ConfirmDialog.Create(spec);
                Assert.Same(dialog.CancelButton, dialog.AcceptButton);  // Enter cancels
                Assert.Same(dialog.CancelButton, dialog.ActiveControl); // the first focus is on Cancel
                return 0;
            }));
        }

        var start = PackagePrompts.ApprovalFor(plan, 0, waiver);
        Assert.True(start.RunsAfterInstall);
        Assert.Same(waiver, start.SignatureWaiver);
        Assert.False(PackagePrompts.ApprovalFor(plan, 1, waiver).RunsAfterInstall);
    }

    [Fact]
    public async Task The_manual_dialogs_keep_the_check_by_default_and_the_waiver_names_the_file_and_what_DSM_read()
    {
        using var rig = new PlanRig();
        rig.Nas.On("SYNO.Core.Package.Installation", "upload", PlanRig.Envelope("""{"task_id":"up1","id":"Manual","name":"Manual App","version":"2.1-3","status":"installed"}"""));
        var path = Path.Combine(TestPaths.NewTempDirectory(), "tool.spk");
        File.WriteAllText(path, "spk-bytes");
        var plan = await rig.Service.UploadManualAsync(path);
        var waiver = plan.WaiveSignatureCheck();

        InLanguage("pl", () => Sta.Run(() =>
        {
            var confirm = PackagePrompts.ForManual("tool.spk", out var waiverChoice);
            Assert.Equal(1, waiverChoice);
            Assert.Equal(["&Zainstaluj plik", "Pomiń &weryfikację podpisu…"], confirm.Actions);
            Assert.Contains("sprawdzić podpis kodu", confirm.Message);
            using (var dialog = ConfirmDialog.Create(confirm))
            {
                Assert.Same(Buttons(dialog)[0], dialog.AcceptButton);
            }

            var spec = PackagePrompts.ForManualWaiver(waiver);
            Assert.True(spec.CancelIsDefault);
            var line = Assert.Single(spec.ListItems!);
            foreach (var part in new[] { "Manual App 2.1-3", "(identyfikator Manual)", "zastąpi zainstalowany pakiet", "plik: " + Path.GetFullPath(path), "bez kontroli podpisu kodu" })
            {
                Assert.Contains(part, line);
            }

            Assert.Contains("wysłany plik zostanie usunięty", spec.Message);
            using var waiverDialog = ConfirmDialog.Create(spec);
            Assert.Same(waiverDialog.CancelButton, waiverDialog.AcceptButton);
            return 0;
        }));
        Assert.Contains("file: " + Path.GetFullPath(path), InLanguage("en", () => Strings.PkgWaiveManualLine(plan)));
    }

    [Fact]
    public void The_new_texts_exist_in_both_languages_and_never_call_md5_proof_of_authenticity()
    {
        var texts = new Func<string>[]
        {
            () => Strings.PkgSignatureNote, () => Strings.PkgWaiveMessage(true), () => Strings.PkgWaiveMessage(false), () => Strings.PkgWaiveManualMessage,
            () => Strings.PkgSignatureRefusalHint, () => Strings.PkgConfirmManual("a.spk"), () => Strings.PkgSignaturePart(SignatureCheck.Requested),
            () => Strings.PkgSignaturePart(SignatureCheck.Waived), () => Strings.PkgManualDiscarded("a.spk", true), () => Strings.PkgManualDiscarded("a.spk", false),
            () => Strings.PkgSignatureSkippedNote(["a 1.0"]), () => Strings.PkgWaiveTitle, () => Strings.PkgWaiveButton,
        };
        foreach (var text in texts)
        {
            var pl = InLanguage("pl", text);
            var en = InLanguage("en", text);
            Assert.False(string.IsNullOrWhiteSpace(pl));
            Assert.NotEqual(pl, en);
            foreach (var value in new[] { pl, en })
            {
                if (value.Contains("MD5", StringComparison.Ordinal))
                {
                    Assert.True(value.Contains("nie jest dowodem autentyczności", StringComparison.Ordinal) || value.Contains("is not proof of authenticity", StringComparison.Ordinal), value);
                }

                Assert.DoesNotContain("zweryfikowan", value, StringComparison.OrdinalIgnoreCase);   // nothing is called verified or authentic
                Assert.DoesNotContain(" verified", value, StringComparison.OrdinalIgnoreCase);
            }
        }

        // A missing signature is named as one possible reason only ("if"), and nothing was repeated.
        Assert.StartsWith("Jeśli DSM odmówił, bo pakiet nie ma podpisu", InLanguage("pl", () => Strings.PkgSignatureRefusalHint));
        Assert.EndsWith("Niczego nie powtórzono.", InLanguage("pl", () => Strings.PkgSignatureRefusalHint));
        Assert.StartsWith("If DSM refused because the package is unsigned", InLanguage("en", () => Strings.PkgSignatureRefusalHint));
        Assert.EndsWith("Nothing was repeated.", InLanguage("en", () => Strings.PkgSignatureRefusalHint));
    }

    [Fact]
    public async Task A_refusal_with_the_check_requested_adds_the_hint_only_where_a_waiver_was_possible()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "1.0")).Compound(Compound.Refused(4501));
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", source: "others"));
        var approval = plan.Approve(true);
        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.ExecutePlanAsync(approval));

        // The plain reason stays (one-step refusal); the hint is added after it by the window.
        var reason = InLanguage("pl", () => Strings.PkgError(ex));
        Assert.Equal(InLanguage("pl", () => Strings.PkgError(ex.InnerException!)), reason);
        Assert.True(SignatureOutcome.MayBeSignatureRefusal(approval, ex));
    }

    private static List<Button> Buttons(Control root)
    {
        var found = new List<Button>();
        foreach (Control child in root.Controls)
        {
            if (child is Button button)
            {
                found.Add(button);
            }

            found.AddRange(Buttons(child));
        }

        return found;
    }
}
