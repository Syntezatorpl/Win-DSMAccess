using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// One thing wrong in a form: the key of the field it concerns, the localized sentence and the keys of
/// the fields it relates to (a minimum and a maximum, a password and its confirmation). The sentence never contains a secret.
/// </summary>
internal sealed record FieldProblem(string Key, string Message, IReadOnlyList<string> Related)
{
    public FieldProblem(string key, string message)
        : this(key, message, [])
    {
    }
}

/// <summary>
/// The result of checking a form: no problem, or every problem found, in the order the fields are on screen. The first problem decides where
/// the focus goes after the message is dismissed; all of them are listed in the form's error summary. Build with <see cref="Fail"/>,
/// <see cref="Add"/> or <see cref="From"/>.
/// </summary>
internal sealed class FieldCheck
{
    private readonly List<FieldProblem> _problems = [];

    public static FieldCheck Ok => new();

    public IReadOnlyList<FieldProblem> Problems => _problems;

    public bool IsValid => _problems.Count == 0;

    public static FieldCheck Fail(string key, string message, params string[] related) => new FieldCheck().Add(key, message, related);

    public FieldCheck Add(string key, string message, params string[] related)
    {
        _problems.Add(new FieldProblem(key, message, related));
        return this;
    }

    /// <summary>The findings of a Core check, with the sentence of each; <paramref name="keyOf"/> maps a Core key to the form's field key.</summary>
    public static FieldCheck From(IEnumerable<InputProblem> problems, Func<InputProblem, string>? keyOf = null)
    {
        var check = new FieldCheck();
        foreach (var problem in problems)
        {
            var key = keyOf?.Invoke(problem) ?? problem.Key;
            check._problems.Add(new FieldProblem(key, Strings.Input(problem), problem.RelatedKey is { } related ? [keyOf?.Invoke(problem with { Key = related }) ?? related] : []));
        }

        return check;
    }

    /// <summary>The check of one Core finding (or none): valid when <paramref name="problem"/> is null.</summary>
    public static FieldCheck FromOne(InputProblem? problem, Func<InputProblem, string>? keyOf = null) => From(problem is null ? [] : [problem], keyOf);

    /// <summary>The check of one value: <paramref name="problem"/> targeted at <paramref name="key"/>, or valid when null.</summary>
    public static FieldCheck When(string? problem, string key, params string[] related) => problem is null ? Ok : Fail(key, problem, related);
}

/// <summary>How a request made from an open form ended, as far as the program can tell. The form stays open for everything but <see cref="SaveState.Saved"/>.</summary>
internal enum SaveState
{
    /// <summary>DSM answered success: the form closes.</summary>
    Saved,

    /// <summary>The change certainly did not take effect (a DSM error code, a refusal before sending): the form stays with every value.</summary>
    NotApplied,

    /// <summary>The request was sent and the answer is missing (timeout, broken connection, cancelled while in flight): the change may have reached the NAS.</summary>
    OutcomeUnknown,
}

/// <summary>The outcome of the commit of a <see cref="FieldsDialog"/>. <see cref="Message"/> is the sentence shown in the form (empty: nothing to say).</summary>
internal sealed record SaveOutcome(SaveState State, string Message = "", string? FocusKey = null)
{
    public static SaveOutcome Saved { get; } = new(SaveState.Saved);

    /// <summary>The commit decided not to send (the user answered "no" to a last question): the form stays, silently.</summary>
    public static SaveOutcome Declined(string? focusKey = null) => new(SaveState.NotApplied, string.Empty, focusKey);

    public static SaveOutcome NotApplied(string message, string? focusKey = null) => new(SaveState.NotApplied, message, focusKey);

    public static SaveOutcome Unknown(string message) => new(SaveState.OutcomeUnknown, message);

    /// <summary>
    /// Classifies the exception of a single-attempt request: an error code or a refusal before sending proves that nothing changed
    /// (<see cref="SaveState.NotApplied"/>); a timeout, a broken connection or a cancellation proves nothing (<see cref="SaveState.OutcomeUnknown"/>)
    /// and its text says so. <paramref name="describe"/> is the sentence for the failure.
    /// </summary>
    public static SaveOutcome FromFailure(Exception failure, Func<Exception, string> describe, Func<Exception, string?>? focus = null)
    {
        if (failure is InvalidInputException input)
        {
            // A local check refused it before anything was sent: nothing changed. The first finding's key is the field to go back to.
            return NotApplied(Strings.InputSummary(input.Problems), input.Problems.Count > 0 ? input.Problems[0].Key : null);
        }

        if (DsmException.IsCancellation(failure))
        {
            return Unknown(Strings.SaveCancelledUnknown);
        }

        var text = describe(failure);
        return DsmException.ProvesNotApplied(failure) ? NotApplied(text + " " + Strings.SaveNotAppliedNote, focus?.Invoke(failure)) : Unknown(text + " " + Strings.SaveOutcomeUnknownNote);
    }

    /// <summary>
    /// The commit of a <see cref="FieldsDialog"/> for one request: <paramref name="mutation"/> receives the values and a token that is cancelled when
    /// the owning window's <paramref name="lifetime"/> ends or the user stops waiting. Its end becomes an outcome (<see cref="FromFailure"/>); a
    /// mutation that decides there is nothing to send simply returns, which closes the form like a save. <paramref name="focus"/> names the field
    /// a refusal is about (null: the first field).
    /// </summary>
    public static Func<IReadOnlyDictionary<string, object>, CancellationToken, Task<SaveOutcome>> Commit(
        CancellationToken lifetime,
        Func<IReadOnlyDictionary<string, object>, CancellationToken, Task> mutation,
        Func<Exception, string> describe,
        Func<Exception, string?>? focus = null) =>
        async (values, stop) =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, stop);
            return await RunAsync(() => mutation(values, linked.Token), describe, focus);
        };

    /// <summary>Runs <paramref name="mutation"/> and turns its end into an outcome; the commit of a dialog is usually exactly this.</summary>
    public static async Task<SaveOutcome> RunAsync(Func<Task> mutation, Func<Exception, string> describe, Func<Exception, string?>? focus = null)
    {
        try
        {
            await mutation();
            return Saved;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return FromFailure(ex, describe, focus);
        }
    }
}
