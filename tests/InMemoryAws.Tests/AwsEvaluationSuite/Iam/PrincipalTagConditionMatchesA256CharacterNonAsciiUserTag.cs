// Translated from behavioral/iam/check_principal_tag_condition_matches_a_256_character_non_ascii_user_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.principal-tag-condition-matches-a-256-character-non-ascii-user-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrincipalTagConditionMatchesA256CharacterNonAsciiUserTag
{
    private const string Check = "principal-tag-condition-matches-a-256-character-non-ascii-user-tag";

    // 256 characters, 512 bytes in UTF-8: the limit counts characters.
    private static readonly string Team = (new string('\u00fc', 128)) + (new string('\u00f1', 128));
    // The same length and byte count, differing only in the 256th character.
    private static readonly string OtherTeam = Team[..^1] + "\u00f6";
    // A new access key and a new inline policy reach IAM authorization only after propagation.
    private static readonly HashSet<string> Settling = new() { "AccessDenied", "InvalidClientTokenId" };

    /// <summary>
    /// A 256-character tag value of two-byte characters is accepted on a user and an aws:PrincipalTag
    /// condition naming that exact value authorizes the user's own calls; retagged with a value differing
    /// only in its last character, the same user is denied. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_iam-quotas.html Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/access_iam-tags.html
    /// </summary>
    [Test]
    [DisplayName("iam.principal-tag-condition-matches-a-256-character-non-ascii-user-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-behav-ptag-");
        var user = $"{baseValue}-member";
        var target = $"{baseValue}-target";
        Ensure(Team.Length == 256 && Encoding.UTF8.GetBytes(Team).Length == 512, "len(_TEAM) == 256 and len(_TEAM.encode('utf-8')) == 512");

        await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = user,
            Tags = [new Tag { Key = "team", Value = Team }, new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var stored = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            stored.GetValueOrDefault("team") == Team,
            $"ListUserTags returned {(stored.GetValueOrDefault("team") ?? "")!.Length} characters under 'team', expected the 256-character value the user was created with");

        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:ListRoleTags",
                ["Resource"] = $"arn:aws:iam::{ctx.Account}:role/{baseValue}-*",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/team"] = Team } },
            }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "team-gated", PolicyDocument = Dumps(grant) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = "team-gated" }),
            "NoSuchEntity"));

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = target,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new Tag { Key = "marker", Value = baseValue }, new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = target }), "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }), "NoSuchEntity"));
        var member = ctx.IamClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        var listed = await OnceSettled(
            () => member.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = target }),
            "ListRoleTags as the tagged user");
        string? marker = ((listed.Tags ?? []).ToDictionary(t => t.Key, t => t.Value)).GetValueOrDefault("marker");
        Ensure(marker == baseValue, $"the tagged user read marker {Py.Repr(marker)} on its target role, expected {Py.Repr(baseValue)}");

        await iam.TagUserAsync(new TagUserRequest { UserName = user, Tags = [new Tag { Key = "team", Value = OtherTeam }] });
        var retagged = (((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value)).GetValueOrDefault("team");
        Ensure(
            retagged == OtherTeam,
            $"after TagUser the 'team' tag holds {(retagged ?? "")!.Length} characters ending {Py.Repr((retagged ?? "")![^1..])}, expected 256 ending '\u00f6'");

        var error = await OnceRefused(
            () => member.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = target }),
            "ListRoleTags as the retagged user");
        var head = $"User: arn:aws:iam::{ctx.Account}:user/{user} is not authorized to perform: iam:ListRoleTags on resource: role {target} because no identity-based policy allows the iam:ListRoleTags action";
        var got = (error.ErrorCode, error.Message);
        var expected = ("AccessDenied", ExpectedDenial(head, error.Message));
        Ensure(got == expected, $"ListRoleTags after the last character of the tag changed gave {Py.Repr(got)}, expected {Py.Repr(expected)}");
    }

    /// <summary>
    /// `fn()` after the new identity settles; at most ten tries with exponential backoff.
    /// </summary>
    private static async Task<T> OnceSettled<T>(Func<Task<T>> fn, string what)
    {
        var pause = 1.0;
        AmazonServiceException? error = null;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                error = exc;
            }

            if (!Settling.Contains(error!.ErrorCode))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail($"{what} was refused: {Py.Repr(error)}");
    }

    /// <summary>
    /// The error `fn()` raises once a retag reaches authorization; ten tries with backoff. A success
    /// meanwhile is the old tag still in effect; `InvalidClientTokenId` is a front end that has not yet
    /// seen the key.
    /// </summary>
    private static async Task<AmazonServiceException> OnceRefused(Func<Task> fn, string what)
    {
        var pause = 1.0;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "InvalidClientTokenId")
                {
                    return exc;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        throw Fail($"{what} was still allowed after ten tries");
    }

    /// <summary>
    /// `head` and the denial's authorization-details pointer, whose console link and id vary per request:
    /// both are taken from `message` and the link must end in that same id.
    /// </summary>
    private static string ExpectedDenial(string head, string message)
    {
        var found = Py.Search(@"Go to (https://\S+#/authorization-details/)(\S+) for complete", message);
        var (link, authz) = found.Success ? (found.Groups[1].Value, found.Groups[2].Value) : ("<link>/", "<id>");
        return $"{head}. Go to {link}{authz} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authz}";
    }
}
