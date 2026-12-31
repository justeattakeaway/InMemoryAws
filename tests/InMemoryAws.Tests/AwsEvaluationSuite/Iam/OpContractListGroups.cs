// Translated from behavioral/iam/check_op_contract_list_groups.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-groups</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListGroups
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedPathPrefix = "badpath";

    private const string PathPrefixMessage = "The specified value for pathPrefix is invalid. It must begin with the / character and contain only alphanumeric characters and/or / characters.";

    /// <summary>
    /// ListGroups surfaces a freshly created group; malformed PathPrefix -&gt; ValidationError.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-groups")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var groupName = FidelityContext.UniqueName("sim2real-behav-group-");
        var created = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName })).Group;
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        var groups = await ListAll(iam);
        Group? match = (groups.Where(g => g.GroupName == groupName)).FirstOrDefault();
        Ensure(match is not null, $"{groupName} not found in ListGroups output");
        Ensure(match!.Arn == created.Arn, $"expected Arn {Py.Repr(created.Arn)}, got {Py.Repr(match!.Arn)}");
        Ensure(match!.GroupId == created.GroupId, $"expected GroupId {Py.Repr(created.GroupId)}, got {Py.Repr(match!.GroupId)}");
        Ensure(match!.CreateDate is not null, $"expected CreateDate in ListGroups entry, got keys {Py.Repr(match)}");

        // PathPrefix must begin with "/" -- an invalid one is a service-side validation boundary.
        var (code, message) = await Error(() => iam.ListGroupsAsync(new ListGroupsRequest { PathPrefix = RefusedPathPrefix }));
        Ensure(code == "ValidationError", $"expected ValidationError, got {code}");
        Ensure(message == PathPrefixMessage, $"expected message {Py.Repr(PathPrefixMessage)}, got {Py.Repr(message)}");
    }

    private static async Task<List<Group>> ListAll(AmazonIdentityManagementServiceClient iam)
    {
        List<Group> items = [];
        string? marker = null;

        while (true)
        {
            var resp = !string.IsNullOrEmpty(marker) ? await iam.ListGroupsAsync(new ListGroupsRequest { Marker = marker }) : await iam.ListGroupsAsync(new ListGroupsRequest());
            items.AddRange((resp.Groups ?? []));

            if (resp.IsTruncated != true)
            {
                break;
            }

            marker = resp.Marker;
        }

        return items;
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");
}
