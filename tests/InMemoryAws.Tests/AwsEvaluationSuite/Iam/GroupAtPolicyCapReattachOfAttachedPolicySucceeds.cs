// Translated from behavioral/iam/check_group_at_policy_cap_reattach_of_attached_policy_succeeds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.group-at-policy-cap-reattach-of-attached-policy-succeeds</summary>
[Category("AwsEvaluationSuite")]
public sealed class GroupAtPolicyCapReattachOfAttachedPolicySucceeds
{
    private const string Check = "group-at-policy-cap-reattach-of-attached-policy-succeeds";

    private const int Cap = 10;

    /// <summary>
    /// With a group at its 10 managed policy quota, re-attaching one of the 10 succeeds: the quota counts
    /// distinct policies, and the group still lists each once with AttachmentCount 1. Reference:
    /// https://docs.aws.amazon.com/general/latest/gr/iam-service.html
    /// </summary>
    [Test]
    [DisplayName("iam.group-at-policy-cap-reattach-of-attached-policy-succeeds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-behav-capre-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));

        List<string> held = [];

        foreach (var i in Enumerable.Range(0, Cap))
        {
            var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = $"{group}-{i}",
                PolicyDocument = StatementDoc(i),
                Tags = [new Tag { Key = "sim2real", Value = Check }],
            })).Policy.Arn;
            ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
            Ensure(
                arn == $"arn:aws:iam::{ctx.Account}:policy/{group}-{i}",
                $"CreatePolicy returned ARN {Py.Repr(arn)}, not one built from the account and name");
            await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = arn });
            ctx.OnCleanup(Teardown(
                () => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = group, PolicyArn = arn }),
                "NoSuchEntity"));
            held.Add(arn);
        }

        var want = held.Order(StringComparer.Ordinal).ToList();
        var atCap = await WaitFor(ctx, iam, group, want);
        Ensure(atCap.SequenceEqual(want), $"the group lists {atCap.Count} policies before the re-attach");

        var again = held[^1];
        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = again });

        var after = await WaitFor(ctx, iam, group, want);
        Ensure(after.SequenceEqual(want), $"after the re-attach the group lists {after.Count} entries, {after.ToHashSet().Count} distinct");
        var deadline = FidelityTime.Monotonic() + 60.0;

        List<string> names = default!;
        int count = 0;
        while (true)
        {
            count = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = again })).Policy.AttachmentCount!.Value;
            var page = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest { PolicyArn = again, EntityFilter = "Group" });
            names = (page.PolicyGroups ?? []).Select(g => g.GroupName).ToList();

            if ((count == 1 && names.SequenceEqual([group])) || FidelityTime.Monotonic() > deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(count == 1, $"the re-attached policy reports AttachmentCount {Py.Repr(count)}");
        Ensure(names.SequenceEqual([group]), $"the re-attached policy names groups {Py.Repr(names)}");
    }

    private static async Task<List<string>> Attachments(AmazonIdentityManagementServiceClient iam, string group)
    {
        List<string> found = [];

        await foreach (var page in iam.Paginators.ListAttachedGroupPolicies(new ListAttachedGroupPoliciesRequest { GroupName = group }).Responses)
        {
            found.AddRange((page.AttachedPolicies ?? []).Select(p => p.PolicyArn));
        }

        return found;
    }

    /// <summary>
    /// Poll until the group lists exactly `want` (as a sorted list) or the deadline passes.
    /// </summary>
    private static async Task<List<string>> WaitFor(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string group, List<string> want)
    {
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 60.0 : Math.Max(5.0, Math.Min(60.0, left!.Value - 90)));
        var got = (await Attachments(iam, group)).Order(StringComparer.Ordinal).ToList();

        while (!got.SequenceEqual(want) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            got = (await Attachments(iam, group)).Order(StringComparer.Ordinal).ToList();
        }

        return got;
    }

    private static string StatementDoc(int i)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = $"Cap{Py.Str(i)}",
                ["Effect"] = "Deny",
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = $"arn:aws:sqs:*:*:sim2real-never-{Py.Str(i)}",
            }),
        });
    }
}
