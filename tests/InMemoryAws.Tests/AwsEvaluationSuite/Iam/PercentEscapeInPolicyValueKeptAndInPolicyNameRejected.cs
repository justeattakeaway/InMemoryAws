// Translated from behavioral/iam/check_percent_escape_in_policy_value_kept_and_in_policy_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.percent-escape-in-policy-value-kept-and-in-policy-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PercentEscapeInPolicyValueKeptAndInPolicyNameRejected
{
    private const string Check = "percent-escape-in-policy-value-kept-and-in-policy-name-rejected";

    // A field, not a constant: the SDK's analyzer refuses the constant.
    private static readonly string Escaped = "a%2Fb";
    private const string EscapedPercent = "c%25d";

    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
            ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["sts:ExternalId"] = Escaped } },
        }),
    });

    private static readonly string PermissionsPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "s3:ListBucket",
            ["Resource"] = "arn:aws:s3:::sim2real-doc",
            ["Condition"] = new JsonObject { ["StringLike"] = new JsonObject { ["s3:prefix"] = new JsonArray(Escaped, EscapedPercent) } },
        }),
    });

    private static readonly List<Tag> Tags = [new Tag { Key = "sim2real", Value = Check }];

    /// <summary>
    /// A literal %2F or %25 inside a policy value is percent-encoded again on the wire and survives one
    /// URL-decode unchanged, while the same escape in a policy name is refused and stores nothing.
    /// </summary>
    [Test]
    [DisplayName("iam.percent-escape-in-policy-value-kept-and-in-policy-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = TrustPolicy, Tags = Tags });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "sim2real-inline",
            PolicyDocument = PermissionsPolicy,
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "sim2real-inline" }),
            "NoSuchEntity"));

        // The SDK leaves a document as it is on the wire, so its one decoding is also the wire text's.
        var raw = (await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = "sim2real-inline" })).PolicyDocument;
        Ensure(
            raw.Contains("%252F", StringComparison.Ordinal) && raw.Contains("%2525", StringComparison.Ordinal),
            $"GetRolePolicy: a literal %2F / %25 must be encoded again as %252F / %2525, got {Py.Repr(raw)}");
        JsonNode? values = JsonNode.Parse(Uri.UnescapeDataString(raw))!["Statement"]![0]!["Condition"]!["StringLike"]!["s3:prefix"];
        Ensure(
            Py.Equal(values, new JsonArray(Escaped, EscapedPercent)),
            $"GetRolePolicy: one URL-decode must give back {Py.Repr(new List<string> { Escaped, EscapedPercent })}, got {Py.Repr(values)}");

        raw = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.AssumeRolePolicyDocument;
        Ensure(raw.Contains("%252F", StringComparison.Ordinal), $"GetRole: a literal %2F must be encoded again as %252F, got {Py.Repr(raw)}");
        JsonNode? externalId = JsonNode.Parse(Uri.UnescapeDataString(raw))!["Statement"]![0]!["Condition"]!["StringEquals"]!["sts:ExternalId"];
        Ensure(Py.Equal(externalId, Escaped), $"GetRole: one URL-decode must give back {Py.Repr(Escaped)}, got {Py.Repr(externalId)}");

        var (code, message) = await Error(() => iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = Escaped,
            PolicyDocument = PermissionsPolicy,
        }));
        Ensure(code == "ValidationError", $"a '%' in a policy name must be refused ValidationError, got {Py.Repr(code)}");
        var expected = "The specified value for policyName is invalid. It must contain only alphanumeric characters and/or the following: +=,.@_-";
        Ensure(message == expected, $"expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        var names = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = role })).PolicyNames ?? []);
        Ensure(names.SequenceEqual(["sim2real-inline"]), $"a refused PutRolePolicy must store nothing, got {Py.Repr(names)}");
    }

    /// <summary>
    /// `(code, message)` of a refused call; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
}
