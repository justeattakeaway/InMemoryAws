// Translated from behavioral/iam/check_op_contract_list_groups_path_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listGroups-path-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListGroupsPathPrefix
{
    /// <summary>
    /// PathPrefix filtering returns exactly the groups under our unique path; a Marker IAM never issued is
    /// rejected.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listGroups-path-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var suffix = FidelityContext.UniqueName("sim2real-batch09-grp");
        var path = $"/{suffix}/";
        var nameA = $"{suffix}-a";
        var nameB = $"{suffix}-b";
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = nameA, Path = path });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = nameA }));
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = nameB, Path = path });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = nameB }));

        var resp = await iam.ListGroupsAsync(new ListGroupsRequest { PathPrefix = path });
        HashSet<string> names = (resp.Groups ?? []).Select(g => g.GroupName).ToHashSet();
        Ensure(names.SetEquals([nameA, nameB]), $"expected exactly {{name_a, name_b}}, got {Py.Repr(names)}");

        foreach (var g in (resp.Groups ?? []))
        {
            Ensure(g.Path == path, "g__2['Path'] == path");
        }

        // Error boundary: a Marker that was never issued by IAM is rejected, not silently accepted.
        // (MaxItems=0 cannot exercise this: botocore's own param validator rejects it before the
        // request leaves the SDK, so the target is never asked.)
        var (code, message) = await Error(() => iam.ListGroupsAsync(new ListGroupsRequest { Marker = "not-a-real-continuation-token" }));
        Ensure(code == "ValidationError", $"unexpected error code {code}");
        Ensure(message == "Invalid Marker.", $"expected message 'Invalid Marker.', got {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
