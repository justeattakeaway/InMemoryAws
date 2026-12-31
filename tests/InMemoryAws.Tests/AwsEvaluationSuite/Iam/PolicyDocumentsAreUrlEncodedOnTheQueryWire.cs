// Translated from behavioral/iam/check_policy_documents_are_url_encoded_on_the_query_wire.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-documents-are-url-encoded-on-the-query-wire</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyDocumentsAreUrlEncodedOnTheQueryWire
{
    private const string Check = "policy-documents-are-url-encoded-on-the-query-wire";

    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly string UpdatedTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    // A space, '+', '&' and '<' in a resource exercise both the URL encoding and the XML escaping.
    private static readonly string PermissionsPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "s3:GetObject",
            ["Resource"] = "arn:aws:s3:::sim2real-doc/a b+c&<d>",
        }),
    });

    private static readonly List<Tag> Tags = [new Tag { Key = "sim2real", Value = Check }];

    /// <summary>
    /// Role trust policies, inline policies and managed policy versions come back percent-encoded inside
    /// the XML, and exactly one URL-decode restores the submitted JSON, across get, list and update.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-documents-are-url-encoded-on-the-query-wire")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = $"/sim2real/{FidelityContext.UniqueName("p-")}/";

        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        // The SDK leaves documents as they are on the wire: URL-encoded.
        var raw = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, Path = path, AssumeRolePolicyDocument = TrustPolicy, Tags = Tags })).Role.AssumeRolePolicyDocument;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        AssertEncodedOnce("CreateRole response", raw, TrustPolicy);

        raw = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.AssumeRolePolicyDocument;
        AssertEncodedOnce("GetRole response", raw, TrustPolicy);

        var listed = (await iam.ListRolesAsync(new ListRolesRequest { PathPrefix = path })).Roles ?? [];
        Ensure(listed.Count == 1, $"ListRoles response: expected exactly one document element, got {listed.Count}");
        raw = listed[0].AssumeRolePolicyDocument;
        AssertEncodedOnce("ListRoles response", raw, TrustPolicy);

        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = role, PolicyDocument = UpdatedTrustPolicy });
        raw = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.AssumeRolePolicyDocument;
        AssertEncodedOnce("GetRole after UpdateAssumeRolePolicy response", raw, UpdatedTrustPolicy);

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "sim2real-inline",
            PolicyDocument = PermissionsPolicy,
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "sim2real-inline" }),
            "NoSuchEntity"));
        raw = (await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = "sim2real-inline" })).PolicyDocument;
        AssertEncodedOnce("GetRolePolicy response", raw, PermissionsPolicy);

        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = path, Tags = Tags });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = "sim2real-inline",
            PolicyDocument = PermissionsPolicy,
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = "sim2real-inline" }),
            "NoSuchEntity"));
        raw = (await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = "sim2real-inline" })).PolicyDocument;
        AssertEncodedOnce("GetUserPolicy response", raw, PermissionsPolicy);

        var policyName = FidelityContext.UniqueName("sim2real-behav-policy-");
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            Path = path,
            PolicyDocument = PermissionsPolicy,
            Tags = Tags,
        })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
        raw = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v1" })).PolicyVersion.Document;
        AssertEncodedOnce("GetPolicyVersion response", raw, PermissionsPolicy);
    }

    /// <summary>
    /// `text` holds one percent-encoded copy of `sent` that a single URL-decode restores.
    /// </summary>
    private static void AssertEncodedOnce(string where, string text, string sent)
    {
        Ensure(
            !text.Contains("{", StringComparison.Ordinal) && !text.Contains("\"", StringComparison.Ordinal),
            $"{where}: the document must be URL-encoded on the wire, got raw JSON {Py.Repr(Py.Head(text, 120))}");
        Ensure(
            text.StartsWith("%7B", StringComparison.Ordinal) && text.Contains("%22", StringComparison.Ordinal),
            $"{where}: expected a percent-encoded JSON object (%7B ... %22), got {Py.Repr(Py.Head(text, 120))}");
        var decoded = Uri.UnescapeDataString(text);
        Ensure(
            Py.Equal(JsonNode.Parse(decoded), JsonNode.Parse(sent)),
            $"{where}: one URL-decode must restore the submitted document; sent {Py.Repr(sent)}, got {Py.Repr(decoded)}");
    }
}
