// Translated from behavioral/iam/check_inline_policy_put_preserves_document_bytes_and_rejects_malformed_shapes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.inline-policy-put-preserves-document-bytes-and-rejects-malformed-shapes</summary>
[Category("AwsEvaluationSuite")]
public sealed class InlinePolicyPutPreservesDocumentBytesAndRejectsMalformedShapes
{
    private const string Check = "inline-policy-put-preserves-document-bytes-and-rejects-malformed-shapes";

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

    // Deliberately unusual key order and inner spacing, so the byte-exact comparison below is a
    // real test of what AWS stores rather than an accident of a canonical serialization both the
    // check and the target happen to produce.
    private const string ValidDocument = "{\"Statement\": [{\"Resource\": \"*\", \"Action\": \"s3:ListBucket\", \"Effect\": \"Allow\"}], \"Version\": \"2012-10-17\"}";

    private static readonly string StatementWrongType = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = "nope" });

    private static readonly string InvalidEffect = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Maybe", ["Action"] = "iam:GetUser", ["Resource"] = "*" }),
    });

    private static readonly List<Tag> Tags = [new Tag { Key = "sim2real", Value = Check }];

    /// <summary>
    /// Put{Role,User,Group}Policy refuses a Statement of the wrong type and an Effect outside Allow/Deny
    /// with MalformedPolicyDocument, storing nothing; a valid document submitted on the same resource
    /// round-trips through Get{Role,User,Group}Policy byte-exact after URL-decoding.
    /// </summary>
    [Test]
    [DisplayName("iam.inline-policy-put-preserves-document-bytes-and-rejects-malformed-shapes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = TrustPolicy, Tags = Tags });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));

        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = Tags });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));

        var group = FidelityContext.UniqueName("sim2real-behav-group-");
        // CreateGroup takes no Tags
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }));

        List<(string Kind, string Name, Func<string, string, Task> Put, Func<string, Task<string>> Get, Func<Task<List<string>>> List, Func<string, Task> Delete)> resources =
        [
            ("role", role,
                (policy, document) => iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = policy, PolicyDocument = document }),
                async policy => (await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = policy })).PolicyDocument,
                async () => (await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = role })).PolicyNames ?? [],
                policy => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy })),
            ("user", user,
                (policy, document) => iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = policy, PolicyDocument = document }),
                async policy => (await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = policy })).PolicyDocument,
                async () => (await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? [],
                policy => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = policy })),
            ("group", group,
                (policy, document) => iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = group, PolicyName = policy, PolicyDocument = document }),
                async policy => (await iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = group, PolicyName = policy })).PolicyDocument,
                async () => (await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group })).PolicyNames ?? [],
                policy => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = policy })),
        ];

        foreach (var (kind, _, putPolicy, getPolicy, listPolicies, deletePolicy) in resources)
        {
            var badStatementName = "sim2real-bad-statement-type";
            var badEffectName = "sim2real-bad-effect-enum";
            var goodName = "sim2real-good";

            var (code, message) = await Error(() => putPolicy(badStatementName, StatementWrongType));
            Ensure(
                code == "MalformedPolicyDocument",
                $"{kind}: a Statement that is a string, not an array, must be refused MalformedPolicyDocument, got {code}");
            Ensure(message == "Syntax errors in policy.", $"{kind}: expected the exact message 'Syntax errors in policy.', got {Py.Repr(message)}");

            (code, message) = await Error(() => putPolicy(badEffectName, InvalidEffect));
            Ensure(code == "MalformedPolicyDocument", $"{kind}: an Effect outside Allow/Deny must be refused MalformedPolicyDocument, got {code}");
            Ensure(message == "Syntax errors in policy.", $"{kind}: expected the exact message 'Syntax errors in policy.', got {Py.Repr(message)}");

            foreach (var badName in new[] { badStatementName, badEffectName })
            {
                (code, message) = await Error(() => getPolicy(badName));
                Ensure(code == "NoSuchEntity", $"{kind}: a refused PutPolicy must not persist; GetPolicy({Py.Repr(badName)}) gave {code}");
                var expected = $"The {kind} policy with name {badName} cannot be found.";
                Ensure(message == expected, $"{kind}: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
            }

            await putPolicy(goodName, ValidDocument);
            ctx.OnCleanup(() => deletePolicy(goodName));

            var names = await listPolicies();
            Ensure(
                names.SequenceEqual([goodName]),
                $"{kind}: expected only {Py.Repr(goodName)} stored, got {Py.Repr(names)} \u2014 a refused PutPolicy must leave nothing behind");

            // The SDK leaves the document as it is on the wire: URL-encoded.
            var raw = await getPolicy(goodName);
            var decoded = Uri.UnescapeDataString(raw);
            Ensure(
                decoded == ValidDocument,
                $"{kind}: the stored document must round-trip byte-exact after URL-decoding; submitted {Py.Repr(ValidDocument)}, got {Py.Repr(decoded)}");
        }
    }

    /// <summary>
    /// `(code, message)` of a call real AWS refuses. An unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected a rejection, but the call SUCCEEDED");
}
