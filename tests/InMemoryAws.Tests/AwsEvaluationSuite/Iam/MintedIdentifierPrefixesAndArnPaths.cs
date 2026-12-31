// Translated from behavioral/iam/check_minted_identifier_prefixes_and_arn_paths.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.minted-identifier-prefixes-and-arn-paths</summary>
[Category("AwsEvaluationSuite")]
public sealed class MintedIdentifierPrefixesAndArnPaths
{
    private const string Check = "minted-identifier-prefixes-and-arn-paths";

    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });
    private static readonly string AllowS3List = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    });

    // Every IAM-minted unique id is an uppercase-alphanumeric token carrying an entity-kind prefix.
    // The model's idType only constrains length to 16..128; real IAM mints 21 characters for
    // entities and 20 for an access key id (AKIA + 16).
    private static readonly Regex IdRe = new Regex(@"^[A-Z0-9]+$", RegexOptions.CultureInvariant);
    // A field, not a constant: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string Path = "/sim2real-behav/idshape/";
    private static readonly List<IamTag> CleanupTags = [new IamTag { Key = "sim2real", Value = Check }];

    /// <summary>
    /// IAM unique ids carry their entity prefix and fixed width (AIDA/AROA/AGPA/ANPA/AIPA/AKIA), ARNs
    /// compose as arn:aws:iam::&lt;account&gt;:&lt;kind&gt;&lt;path&gt;&lt;name&gt;, the secret is never
    /// listed, and a rename keeps the UserId while rewriting the ARN. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_identifiers.html
    /// </summary>
    [Test]
    [DisplayName("iam.minted-identifier-prefixes-and-arn-paths")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        void AssertArn<T, T2>(T kind, string arn, T2 name)
        {
            var expected = $"arn:aws:iam::{account}:{kind}{Path}{Py.Str(name)}";
            Ensure(arn == expected, $"{kind} ARN must compose path and name exactly: {Py.Repr(arn)} != {Py.Repr(expected)}");
            var parts = arn.Split(":").ToList();
            Ensure(parts[3] == "", $"IAM is global so the ARN region field must be empty, got {Py.Repr(arn)}");
        }

        // --- User: AIDA. The user is renamed at the end of the check, so teardown addresses it
        // through `live`, which always holds its current name.
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        var live = new Dictionary<string, string> { ["user"] = user };
        var createdUser = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = Path, Tags = CleanupTags })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = live["user"] }));
        AssertId("user", createdUser.UserId, "AIDA");
        AssertArn("user", createdUser.Arn, user);
        Ensure(createdUser.Path == Path, $"CreateUser must echo the Path, got {Py.Repr(createdUser.Path)}");

        // --- Role: AROA
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        var createdRole = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = Path,
            Tags = CleanupTags,
        })).Role;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        AssertId("role", createdRole.RoleId, "AROA");
        AssertArn("role", createdRole.Arn, role);

        // --- Group: AGPA. CreateGroup has no Tags parameter -- IAM groups cannot be tagged.
        var group = FidelityContext.UniqueName("sim2real-behav-group-");
        var createdGroup = (await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = Path })).Group;
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }));
        AssertId("group", createdGroup.GroupId, "AGPA");
        AssertArn("group", createdGroup.Arn, group);

        // --- Managed policy: ANPA
        var policyName = FidelityContext.UniqueName("sim2real-behav-pol-");
        var createdPolicy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = AllowS3List,
            Path = Path,
            Tags = CleanupTags,
        })).Policy;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = createdPolicy.Arn }));
        AssertId("policy", createdPolicy.PolicyId, "ANPA");
        AssertArn("policy", createdPolicy.Arn, policyName);
        Ensure(
            createdPolicy.DefaultVersionId == "v1",
            $"a new managed policy's default version must be v1, got {Py.Repr(createdPolicy.DefaultVersionId)}");

        // --- Instance profile: AIPA
        var profile = FidelityContext.UniqueName("sim2real-behav-prof-");
        var createdProfile = (await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profile,
            Path = Path,
            Tags = CleanupTags,
        })).InstanceProfile;
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }));
        AssertId("instance profile", createdProfile.InstanceProfileId, "AIPA");
        AssertArn("instance-profile", createdProfile.Arn, profile);

        // --- Access key: AKIA, and the secret is write-once.
        var createdKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = createdKey.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = live["user"], AccessKeyId = keyId }));
        AssertId("access key", keyId, "AKIA", expectedLen: 20);
        Ensure(
            createdKey.SecretAccessKey.Length == 40,
            $"an IAM secret access key is a 40-character token, got length {createdKey.SecretAccessKey.Length}");
        var listed = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []).Where(k => k.AccessKeyId == keyId).ToList();
        Ensure(listed.Count == 1, $"the created access key must appear exactly once in ListAccessKeys: {Py.Repr(listed)}");
        // "SecretAccessKey" not in listed[0]: the .NET SDK's AccessKeyMetadata has no such member to answer.
        Ensure(listed[0].UserName == user, $"AccessKeyMetadata must attribute the key to its user, got {Py.Repr(listed[0].UserName)}");

        // --- Renaming a user keeps its UniqueId and rewrites its ARN: the id is the stable handle,
        // the ARN is derived. A name-keyed emulator gets this wrong in one direction or the other.
        var renamed = FidelityContext.UniqueName("sim2real-behav-user-r-");
        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = user, NewUserName = renamed });
        live["user"] = renamed;
        var after = (await iam.GetUserAsync(new GetUserRequest { UserName = renamed })).User;
        Ensure(
            after.UserId == createdUser.UserId,
            $"UpdateUser must preserve UserId; was {Py.Repr(createdUser.UserId)}, now {Py.Repr(after.UserId)}");
        AssertArn("user", after.Arn, renamed);
        // The key still belongs to the renamed user, addressed by the new name.
        var keysAfter = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = renamed })).AccessKeyMetadata ?? []);
        Ensure(
            (keysAfter.Select(k => k.AccessKeyId).ToList()).SequenceEqual([keyId]),
            $"the access key must follow the renamed user, got {Py.Repr(keysAfter)}");
        Ensure(keysAfter[0].UserName == renamed, $"AccessKeyMetadata.UserName must track the rename, got {Py.Repr(keysAfter[0].UserName)}");
    }

    private static void AssertId(string kind, string value, string prefix, int expectedLen = 21)
    {
        Ensure(
            value.StartsWith(prefix, StringComparison.Ordinal),
            $"{kind} unique id must carry the documented {Py.Repr(prefix)} prefix, got {Py.Repr(value)}");
        Ensure(Py.MatchStart(IdRe, value).Success, $"{kind} unique id must be uppercase alphanumeric, got {Py.Repr(value)}");
        Ensure(value.Length == expectedLen, $"{kind} unique id must be {expectedLen} characters, got {value.Length} for {Py.Repr(value)}");
    }
}
