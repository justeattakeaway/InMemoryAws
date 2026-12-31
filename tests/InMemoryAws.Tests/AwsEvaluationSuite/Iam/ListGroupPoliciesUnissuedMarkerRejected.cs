// Translated from behavioral/iam/check_list_group_policies_unissued_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-group-policies-unissued-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListGroupPoliciesUnissuedMarkerRejected
{
    /// <summary>
    /// ListGroupPolicies refuses a Marker it never issued, while the Marker it did issue for the same group
    /// resumes the listing at the second inline policy.
    /// </summary>
    [Test]
    [DisplayName("iam.list-group-policies-unissued-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-gpmark-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));

        List<string> names = [];

        foreach (var (label, action) in new[] { ("alpha", "sns:ListTopics"), ("bravo", "sqs:ListQueues") })
        {
            var name = $"{label}-reader";
            await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest
            {
                GroupName = group,
                PolicyName = name,
                PolicyDocument = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = "*" }),
                }),
            });
            ctx.OnCleanup(Teardown(
                () => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = name }),
                "NoSuchEntity"));
            names.Add(name);
        }

        var first = await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group, MaxItems = 1 });
        Ensure(
            first.IsTruncated == true && !string.IsNullOrEmpty(first.Marker),
            $"a MaxItems=1 listing of two inline policies was not truncated with a Marker: {Py.Repr(first)}");
        var issued = first.Marker;

        var forged = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{group}/{names[0]}"));
        Ensure(forged != issued, "the made-up Marker coincides with the issued one");
        var got = await Refusal(() => iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group, MaxItems = 1, Marker = forged }));
        Ensure(got == ("ValidationError", "Invalid Marker."), $"a Marker the listing never issued answered {Py.Repr(got)}");

        var rest = await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group, MaxItems = 1, Marker = issued });
        var seen = (List<string>)[.. (first.PolicyNames ?? []), .. (rest.PolicyNames ?? [])];
        Ensure(
            seen.Order(StringComparer.Ordinal).ToList().SequenceEqual(names.Order(StringComparer.Ordinal).ToList()) && seen.Count == 2,
            $"the issued Marker resumed to {Py.Repr((rest.PolicyNames ?? []))} after {Py.Repr((first.PolicyNames ?? []))}; expected the two policies {Py.Repr(names)} once each");
        Ensure(rest.IsTruncated == false, $"the second of two pages reports IsTruncated {Py.Repr(rest.IsTruncated)}");
    }

    /// <summary>
    /// `(code, message)` of the refusal `fn` raises; an unexpected success raises too.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");
}
