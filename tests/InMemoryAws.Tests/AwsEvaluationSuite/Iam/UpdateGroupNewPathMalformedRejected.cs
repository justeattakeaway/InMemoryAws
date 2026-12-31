// Translated from behavioral/iam/check_update_group_new_path_malformed_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-group-new-path-malformed-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateGroupNewPathMalformedRejected
{
    /// <summary>
    /// UpdateGroup rejects a NewPath lacking the required leading and trailing slash with ValidationError,
    /// leaving the group's path unchanged; a well-formed path is accepted.
    /// </summary>
    [Test]
    [DisplayName("iam.update-group-new-path-malformed-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-grp-newpath-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        var originalPath = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Group.Path;
        Ensure(originalPath == "/", $"expected default Path '/', got {Py.Repr(originalPath)}");

        var badPath = "not-a-path";
        var (code, message) = await Error(() => iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = groupName, NewPath = badPath }));
        Ensure(code == "ValidationError", $"expected ValidationError for a path with no slashes, got {code}");
        var expected = "The specified value for newPath is invalid. It must begin and end with / and contain only alphanumeric characters and/or / characters.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Effect absent: the rejected update left the group's path unchanged.
        var after = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Group.Path;
        Ensure(after == originalPath, $"Path changed by a rejected UpdateGroup: {Py.Repr(originalPath)} -> {Py.Repr(after)}");

        // Positive control: a well-formed path is accepted.
        var goodPath = "/sim2real-ok/";
        await iam.UpdateGroupAsync(new UpdateGroupRequest { GroupName = groupName, NewPath = goodPath });
        var accepted = (await iam.GetGroupAsync(new GetGroupRequest { GroupName = groupName })).Group.Path;
        Ensure(accepted == goodPath, $"expected Path {Py.Repr(goodPath)} to be accepted, got {Py.Repr(accepted)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. An unexpected SUCCESS raises,
    /// because an emulator ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects a NewPath with no leading/trailing slash, but it SUCCEEDED and returned {Py.Repr(result)}");
}
