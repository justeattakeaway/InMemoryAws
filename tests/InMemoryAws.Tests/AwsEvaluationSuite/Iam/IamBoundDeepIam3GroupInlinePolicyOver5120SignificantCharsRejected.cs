// Translated from behavioral/iam/check_iam_bound_deep_iam_3_group_inline_policy_over_5120_significant_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-group-inline-policy-over-5120-significant-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3GroupInlinePolicyOver5120SignificantCharsRejected
{
    // IAM quotas reference: "Group policy size: 5,120 characters" (aggregate of a group's inline
    // policies) -- NOT adjustable, so a fixed API constant. IAM does not count whitespace toward it.
    private const int GroupPolicySize = 5120;

    /// <summary>
    /// PutGroupPolicy's 5,120-char limit excludes whitespace: 5,121 significant chars gets LimitExceeded
    /// and stores nothing, 5,120 plus ~4 KB whitespace is accepted and reads back intact, and replacing it
    /// with 5,121 gets LimitExceeded leaving the stored policy unchanged.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-group-inline-policy-over-5120-significant-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-psg-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(() => DeleteGroupFully(iam, group));

        var overText = WithWhitespace(PolicyOfLength(GroupPolicySize + 1));
        Ensure(SignificantLength(overText) == GroupPolicySize + 1, "construction: over document size");

        // ---- negative on an empty group: 5,121 significant chars is REJECTED ----
        var (code, message) = await Rejection(
            () => iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = group, PolicyName = "over", PolicyDocument = overText }),
            "PutGroupPolicy(5121 significant chars, empty group)");
        Ensure(code == "LimitExceeded", $"PutGroupPolicy over the group limit returned {Py.Repr(code)}, expected 'LimitExceeded'");
        var expected = $"Maximum policy size of 5120 bytes exceeded for group {group}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        var names = await GroupPolicyNames(iam, group);
        Ensure(names.Count == 0, $"rejected inline policy left state behind: ListGroupPolicies={Py.Repr(names)}");

        // ---- positive control: exactly 5,120 significant chars + ~4 KB whitespace is ACCEPTED ----
        var atDoc = PolicyOfLength(GroupPolicySize);
        var atText = WithWhitespace(atDoc);
        Ensure(
            SignificantLength(atText) == GroupPolicySize && atText.Length > GroupPolicySize + 4000,
            $"construction: {Py.Repr(SignificantLength(atText))} significant / {Py.Repr(atText.Length)} raw");
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = group, PolicyName = "at-limit", PolicyDocument = atText });
        var got = AsDoc(
            Document((await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = group, PolicyName = "at-limit" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(got, atDoc), "GetGroupPolicy did not read back the 5,120-character policy intact");

        // ---- negative on replace: the same name with 5,121 significant chars is REJECTED ----
        (code, message) = await Rejection(
            () => iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = group, PolicyName = "at-limit", PolicyDocument = overText }),
            "PutGroupPolicy(replace with 5121 significant chars)");
        Ensure(code == "LimitExceeded", $"replacing with an oversize document returned {Py.Repr(code)}, expected 'LimitExceeded'");
        expected = $"Maximum policy size of 5120 bytes exceeded for group {group}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        names = await GroupPolicyNames(iam, group);
        Ensure(names.SequenceEqual(["at-limit"]), $"ListGroupPolicies after the rejected replace: {Py.Repr(names)}");
        var still = AsDoc(
            Document((await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = group, PolicyName = "at-limit" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(still, atDoc), "the rejected replace modified the stored 5,120-character policy");
    }

    private static async Task<List<string>> GroupPolicyNames(AmazonIdentityManagementServiceClient iam, string group)
    {
        var found = new List<string>();
        await foreach (var page in iam.Paginators.ListGroupPolicies(new ListGroupPoliciesRequest { GroupName = group }).Responses)
        {
            foreach (var n in (page.PolicyNames ?? []))
            {
                found.Add(n);
            }
        }

        return found.Order(StringComparer.Ordinal).ToList();
    }

    private static async Task DeleteGroupFully(AmazonIdentityManagementServiceClient iam, string group)
    {
        List<string> names = default!;
        try
        {
            names = await GroupPolicyNames(iam, group);
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "NoSuchEntity")
            {
                return;
            }

            throw;
        }

        foreach (var n in names)
        {
            await Ignore(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = n }), "NoSuchEntity");
        }

        await Ignore(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity");
    }

    private static JsonNode? AsDoc(JsonNode? value)
    {
        if (value is JsonObject)
        {
            return value;
        }

        return JsonNode.Parse(Uri.UnescapeDataString(value!.GetValue<string>()));
    }

    /// <summary>
    /// ClientError (code, message) of fn(); on success, hand the result to on_accept and raise.
    /// </summary>
    private static async Task<(string, string)> Rejection<T>(Func<Task<T>> fn, string what, Action<T>? onAccept = null)
    {
        T resp = default!;
        try
        {
            resp = await fn();
        }
        catch (AmazonServiceException e)
        {
            return (e.ErrorCode, e.Message);
        }

        if (onAccept is not null)
        {
            onAccept(resp);
        }

        throw Fail($"{what} was expected to be rejected but SUCCEEDED");
    }
}
