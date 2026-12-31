// Translated from behavioral/iam/check_op_contract_put_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-put-role-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractPutRolePolicy
{
    private static readonly string TrustDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// PutRolePolicy writes/overwrites an inline policy; a syntactically invalid document is rejected.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-put-role-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustDoc,
            Tags = [new Tag { Key = "sim2real", Value = "true" }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var policyName = "sim2real-inline-policy";
        JsonNode? docV1 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = "arn:aws:s3:::example-bucket/*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = Dumps(docV1) });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName }));

        var got = await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        JsonNode? stmt = Document(got.PolicyDocument)!["Statement"]![0];
        Ensure(Py.Equal(stmt!["Effect"], "Allow"), "stmt['Effect'] == 'Allow'");
        Ensure(Py.Equal(stmt!["Action"], "s3:GetObject"), "stmt['Action'] == 's3:GetObject'");
        Ensure(Py.Equal(stmt!["Resource"], "arn:aws:s3:::example-bucket/*"), "stmt['Resource'] == 'arn:aws:s3:::example-bucket/*'");

        // Same PolicyName re-PUT overwrites the document in place (no versioning for inline policies).
        JsonNode? docV2 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = "arn:aws:s3:::example-bucket-2/*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = Dumps(docV2) });
        var got2 = await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        Ensure(
            Py.Equal(Document(got2.PolicyDocument)!["Statement"]![0]!["Resource"], "arn:aws:s3:::example-bucket-2/*"),
            "got2['PolicyDocument']['Statement'][0]['Resource'] == 'arn:aws:s3:::example-bucket-2/*'");
        var names = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []);
        Ensure(names.SequenceEqual([policyName]), $"overwrite should not create a second inline policy, got {Py.Repr(names)}");

        // Rejection boundary: a syntactically broken policy document is rejected, not stored.
        var (code, message) = await ErrorCode(() => iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-bad-policy",
            PolicyDocument = "{\"Version\": \"2012-10-17\", \"Statement\": [",
        }));
        // Real IAM's wire error code for this shape has no "Exception" suffix.
        Ensure(code == "MalformedPolicyDocument", $"expected MalformedPolicyDocument, got {code}");
        var expected = "Syntax errors in policy.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        var remaining = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []);
        Ensure(!remaining.Contains("sim2real-bad-policy"), "'sim2real-bad-policy' not in remaining");
    }

    /// <summary>
    /// Call fn(); return its (error code, error message). An unexpected SUCCESS raises, because an emulator
    /// ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
