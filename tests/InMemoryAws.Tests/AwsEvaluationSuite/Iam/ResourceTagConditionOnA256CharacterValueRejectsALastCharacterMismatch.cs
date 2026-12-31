// Translated from behavioral/iam/check_resource_tag_condition_on_a_256_character_value_rejects_a_last_character_mismatch.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.resource-tag-condition-on-a-256-character-value-rejects-a-last-character-mismatch</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourceTagConditionOnA256CharacterValueRejectsALastCharacterMismatch
{
    private const string Check = "resource-tag-condition-on-a-256-character-value-rejects-a-last-character-mismatch";

    private const string TagKey = "clearance";
    private static readonly string FullValue = Repeat("fedcba9876543210", 16);
    private static readonly string NearValue = FullValue[..^1] + "Z";
    // A new access key and a new inline policy reach IAM authorization only after propagation.
    private static readonly HashSet<string> Propagating = new() { "AccessDenied", "InvalidClientTokenId" };
    private static readonly string Trust = Dumps(new JsonObject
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
    /// An aws:ResourceTag condition compares all 256 characters of a tag value: a role whose value differs
    /// only in its last character is denied until it carries the exact value. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_iam-quotas.html Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/access_iam-tags.html
    /// </summary>
    [Test]
    [DisplayName("iam.resource-tag-condition-on-a-256-character-value-rejects-a-last-character-mismatch")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var prefix = FidelityContext.UniqueName("sim2real-behav-rtag-");
        var user = $"{prefix}-caller";
        var matchRole = $"{prefix}-match";
        var nearRole = $"{prefix}-near";
        Ensure(FullValue.Length == 256 && NearValue.Length == 256, "len(_FULL_VALUE) == 256 and len(_NEAR_VALUE) == 256");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:GetRole",
                ["Resource"] = $"arn:aws:iam::{ctx.Account}:role/{prefix}-*",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { [$"aws:ResourceTag/{TagKey}"] = FullValue } },
            }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "tag-gated-read", PolicyDocument = Dumps(policy) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = "tag-gated-read" }),
            "NoSuchEntity"));

        await Role(iam, matchRole, FullValue);
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = matchRole }), "NoSuchEntity"));
        await Role(iam, nearRole, NearValue);
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = nearRole }), "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }), "NoSuchEntity"));
        var caller = ctx.IamClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        var got = await Allowed(() => caller.GetRoleAsync(new GetRoleRequest { RoleName = matchRole }), "GetRole on the matching role");
        Dictionary<string, string> seen = (got.Role.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            seen.GetValueOrDefault(TagKey) == FullValue,
            $"the matching role read back {(seen.GetValueOrDefault(TagKey) ?? "")!.Length} characters under {Py.Repr(TagKey)}, expected the 256-character value it was tagged with");

        var denied = await Refusal(() => caller.GetRoleAsync(new GetRoleRequest { RoleName = nearRole }));
        var head = $"User: arn:aws:iam::{ctx.Account}:user/{user} is not authorized to perform: iam:GetRole on resource: role {nearRole} because no identity-based policy allows the iam:GetRole action";
        var expected = ("AccessDenied", WithDetailsPointer(head, denied.Item2));
        Ensure(
            denied == expected,
            $"GetRole on the role whose value differs in its 256th character gave {Py.Repr(denied)}, expected {Py.Repr(expected)}");

        var stored = ((await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = nearRole })).Tags ?? []);
        var nearSeen = stored.ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            nearSeen.GetValueOrDefault(TagKey) == NearValue,
            $"the near role's stored value changed: {(nearSeen.GetValueOrDefault(TagKey) ?? "")!.Length} chars, last {Py.Repr((nearSeen.GetValueOrDefault(TagKey) ?? "")![^1..])}, expected its own value ending 'Z'");

        await iam.TagRoleAsync(new TagRoleRequest { RoleName = nearRole, Tags = [new Tag { Key = TagKey, Value = FullValue }] });
        var retagged = await Allowed(() => caller.GetRoleAsync(new GetRoleRequest { RoleName = nearRole }), "GetRole on the retagged role");
        Ensure(
            retagged.Role.RoleName == nearRole,
            $"GetRole after retagging returned role {Py.Repr(retagged.Role.RoleName)}, expected {Py.Repr(nearRole)}");
    }

    /// <summary>
    /// `(code, message)` of the error `fn` raises once its new key is recognised everywhere; an unexpected
    /// success raises too.
    /// </summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
    {
        var pause = 1.0;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            T result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (err.ErrorCode != "InvalidClientTokenId")
                {
                    return (err.ErrorCode, err.Message);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
                pause = Math.Min(pause * 2, 16.0);
                continue;
            }

            throw Fail($"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
        }

        throw Fail("the new access key was still unrecognised after ten tries");
    }

    /// <summary>
    /// `head` plus the denial's trailing pointer to its per-request authorization details. Only the
    /// pointer's link and authorization id are read back, and the link must name that id.
    /// </summary>
    private static string WithDetailsPointer(string head, string message)
    {
        var (_, _, tail) = Py.Partition(message, head + ". Go to ");
        var (link, _, rest) = Py.Partition(tail, " for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: ");
        var authzId = !string.IsNullOrEmpty(rest) && link.EndsWith($"#/authorization-details/{rest}", StringComparison.Ordinal) ? rest : "<id>";
        return $"{head}. Go to {link ?? "<link>"} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authzId}";
    }

    /// <summary>
    /// `fn()` once the new key and policy take effect; bounded backoff over IAM propagation.
    /// </summary>
    private static async Task<T> Allowed<T>(Func<Task<T>> fn, string what)
    {
        var delay = 1.0;
        AmazonServiceException? last = null;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                last = exc;
            }

            if (!Propagating.Contains(last!.ErrorCode))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail($"{what} still refused: {Py.Repr(last)}");
    }

    private static async Task Role(AmazonIdentityManagementServiceClient iam, string name, string value)
    {
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Trust,
            Tags = [new Tag { Key = TagKey, Value = value }, new Tag { Key = "sim2real", Value = Check }],
        });
    }
}
