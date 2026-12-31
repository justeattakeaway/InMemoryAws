// Translated from behavioral/iam/check_group_eleventh_managed_policy_attach_rejected_at_fixed_quota.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.group-eleventh-managed-policy-attach-rejected-at-fixed-quota</summary>
[Category("AwsEvaluationSuite")]
public sealed class GroupEleventhManagedPolicyAttachRejectedAtFixedQuota
{
    private const string Check = "group-eleventh-managed-policy-attach-rejected-at-fixed-quota";

    private const int GroupPolicyCap = 10;

    /// <summary>
    /// A group holds at most 10 managed policies, a fixed quota: the 11th attach is refused LimitExceeded
    /// and leaves the 10 in place, and once one is detached the same attach succeeds. Reference:
    /// https://docs.aws.amazon.com/general/latest/gr/iam-service.html Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_iam-quotas.html
    /// </summary>
    [Test]
    [DisplayName("iam.group-eleventh-managed-policy-attach-rejected-at-fixed-quota")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-behav-grpcap-");
        var path = $"/{group}/";

        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = path });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));

        List<string> arns = [];

        string arn = "";
        foreach (var n in Enumerable.Range(0, GroupPolicyCap + 1))
        {
            var pname = $"{group}-p{n}";
            arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = pname,
                Path = path,
                PolicyDocument = Document(n),
                Tags = [new Tag { Key = "sim2real", Value = Check }],
            })).Policy.Arn;
            ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
            Ensure(
                arn == $"arn:aws:iam::{ctx.Account}:policy{path}{pname}",
                $"CreatePolicy returned ARN {Py.Repr(arn)}, not one built from the account, path and name");
            arns.Add(arn);
        }

        var within = arns.Take(GroupPolicyCap).ToList();
        var extra = arns[GroupPolicyCap];

        foreach (var arnItem in within)
        {
            arn = arnItem;
            await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = arn });
            ctx.OnCleanup(Teardown(
                () => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = group, PolicyArn = arn }),
                "NoSuchEntity"));
        }

        await AttachedSettles(ctx, iam, group, within.ToHashSet());

        // Registered before the refused call so an accepted attach is still undone.
        ctx.OnCleanup(Teardown(
            () => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = group, PolicyArn = extra }),
            "NoSuchEntity"));
        var (code, message) = await Refusal(() => iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = extra }));
        Ensure(code == "LimitExceeded", $"the 11th managed policy attach answered {Py.Repr(code)}");
        var expected = $"Cannot exceed quota for PoliciesPerGroup: {GroupPolicyCap}";
        Ensure(message == expected, $"LimitExceeded message was {Py.Repr(message)}, expected {Py.Repr(expected)}");

        var held = await Attached(iam, group);
        Ensure(!held.Contains(extra), "the refused policy is listed as attached to the group");
        Ensure(
            held.SetEquals(within.ToHashSet()),
            $"the refusal changed the group's attachments: {held.Count} attached, {within.ToHashSet().Except(held).ToHashSet().Count} of the original 10 missing");

        var entities = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest { PolicyArn = extra, EntityFilter = "Group" });
        Ensure(
            Py.Equal((entities.PolicyGroups ?? []), Array.Empty<object>()),
            $"the refused policy names groups it was never attached to: {Py.Repr((entities.PolicyGroups ?? []))}");

        await iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = group, PolicyArn = within[0] });
        await AttachedSettles(ctx, iam, group, within.Skip(1).ToList().ToHashSet());

        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = extra });
        var final = await AttachedSettles(ctx, iam, group, within.Skip(1).ToList().ToHashSet().Union([extra]).ToHashSet());
        Ensure(final.Count == GroupPolicyCap, $"{final.Count} policies attached after the swap");

        var deadline = FidelityTime.Monotonic() + 60.0;
        List<string> names = [];

        while (!names.SequenceEqual([group]) && FidelityTime.Monotonic() < deadline)
        {
            var page = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest { PolicyArn = extra, EntityFilter = "Group" });
            names = (page.PolicyGroups ?? []).Select(g => g.GroupName).ToList();

            if (!names.SequenceEqual([group]))
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        Ensure(names.SequenceEqual([group]), $"the attached policy lists groups {Py.Repr(names)}");
    }

    /// <summary>
    /// `(code, message)` of a refused call; a call that succeeds raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, answer => $"the call was expected to be refused but returned {Py.Repr(answer)}");

    private static async Task<HashSet<string>> Attached(AmazonIdentityManagementServiceClient iam, string group)
    {
        var arns = new HashSet<string>();

        await foreach (var page in iam.Paginators.ListAttachedGroupPolicies(new ListAttachedGroupPoliciesRequest { GroupName = group }).Responses)
        {
            arns.UnionWith((page.AttachedPolicies ?? []).Select(p => p.PolicyArn));
        }

        return arns;
    }

    /// <summary>
    /// Poll the group's attachments until they equal `want`; raise with the last read if not.
    /// </summary>
    private static async Task<HashSet<string>> AttachedSettles(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string group, HashSet<string> want)
    {
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 60.0 : Math.Max(5.0, Math.Min(60.0, left!.Value - 90)));
        var seen = await Attached(iam, group);

        while (!seen.SetEquals(want))
        {
            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"group attachments never settled: {seen.Count} attached, {want.Except(seen).ToHashSet().Count} expected missing, {seen.Except(want).ToHashSet().Count} unexpected");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            seen = await Attached(iam, group);
        }

        return seen;
    }

    private static string Document(int n)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = $"Slot{Py.Str(n)}",
                ["Effect"] = "Deny",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::sim2real-unused-{Py.Str(n)}/*",
            }),
        });
    }
}
