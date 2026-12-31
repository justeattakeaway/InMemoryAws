// Translated from behavioral/iam__sns/check_xsvc_iam_2_sns_identity_policy_only_authorizes_publish.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSns;

/// <summary>iam__sns.xsvc-iam-2-sns-identity-policy-only-authorizes-publish</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcIam2SnsIdentityPolicyOnlyAuthorizesPublish
{
    private const string Check = "xsvc-iam-2-sns-identity-policy-only-authorizes-publish";

    // Tags that attribute any leftover resource to this check.
    private static readonly List<SnsTag> ResTags =
    [
        new SnsTag { Key = "sim2real", Value = "true" },
        new SnsTag { Key = "sim2real:check", Value = Check },
    ];

    /// <summary>
    /// A same-account identity policy alone authorizes Publish to a topic with the default policy: the user
    /// is refused AuthorizationError without it and gets a MessageId once it is attached. Reference:
    /// https://docs.aws.amazon.com/sns/latest/dg/sns-access-policy-language-api-permissions-reference.html
    /// </summary>
    [Test]
    [DisplayName("iam__sns.xsvc-iam-2-sns-identity-policy-only-authorizes-publish")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sns = ctx.Sns;

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Tags = ResTags,
            Name = FidelityContext.UniqueName("sim2real-xsvc-sns-ip-"),
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));
        var (user, userArn, asUser) = await MintUser(ctx, iam, "sim2real-xsvc-sns-ip-");

        async Task<JsonNode?> TopicPolicyId()
        {
            return JsonNode.Parse(
                ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? [])["Policy"])?["Id"];
        }

        Ensure(
            Py.Equal(await TopicPolicyId(), "__default_policy_ID"),
            $"the topic must carry only AWS's default policy; got Id {Py.Repr(await TopicPolicyId())}");

        async Task<string> Publish()
        {
            return await Outcome(() => asUser.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"probe-{Guid.NewGuid()}" }));
        }

        // --- State 1: no identity policy, default topic policy -> refused with the exact code.
        await Settle(Publish, "AuthorizationError", description: "Publish by a policy-less user before any identity policy exists");

        // --- State 2: change ONE thing -- an identity policy allowing Publish on exactly this topic.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = "publish-this-topic",
            PolicyDocument = Policy(new Dictionary<string, string> { ["Effect"] = "Allow", ["Action"] = "sns:Publish", ["Resource"] = topic }),
        });
        await Settle(Publish, "OK", description: "Publish once the identity policy allows it");
        var resp = await asUser.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"payload-{Guid.NewGuid()}" });
        var mid = resp.MessageId;
        Ensure(
            mid is not null && mid.Length == 36 && mid.Count(c => c == '-') == 4,
            $"an authorized Publish must return a UUID MessageId; got {Py.Repr(resp)}");

        // The resource side never changed: the grant came from the identity policy alone.
        Ensure(
            Py.Equal(await TopicPolicyId(), "__default_policy_ID"),
            $"the topic policy changed during the check (Id {Py.Repr(await TopicPolicyId())}); the positive would not isolate the identity policy");
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []).SequenceEqual(["publish-this-topic"]),
            $"user inline policies are {Py.Repr(((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []))}");
    }

    /// <summary>
    /// The captured AWS error code, or a sentinel that cannot be mistaken for one on success.
    /// </summary>
    private static async Task<string> ErrorCode(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode;
        }

        return "UNEXPECTED_SUCCESS";
    }

    /// <summary>
    /// 'OK' when the real signed call succeeds, else its exact AWS error code.
    /// </summary>
    private static async Task<string> Outcome(Func<Task<PublishResponse>> fn)
    {
        var code = await ErrorCode(fn);
        return code == "UNEXPECTED_SUCCESS" ? "OK" : code;
    }

    /// <summary>
    /// Poll until probe() returns `want` on `streak` consecutive calls (IAM is eventually consistent);
    /// settling on the exact outcome keeps InvalidClientTokenId from reading as a verdict.
    /// </summary>
    private static async Task<List<string>> Settle(Func<Task<string>> probe, string want, string description, int streak = 3, int timeoutS = 120, int intervalS = 2)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        List<string> seen = [];
        var run = 0;

        while (true)
        {
            var got = await probe();
            seen.Add(got);
            run = got == want ? run + 1 : 0;

            if (run >= streak)
            {
                return seen;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail(
                    $"{description}: wanted {Py.Repr(want)} {streak}x in a row within {timeoutS}s; last observations {Py.Repr(seen.TakeLast(12).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    private static string Policy(params Dictionary<string, string>[] statements)
    {
        return Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements.ToList()) });
    }

    /// <summary>
    /// Undo everything a check may have hung on a user, then delete it.
    /// </summary>
    private static async Task PurgeUser(AmazonIdentityManagementServiceClient iam, string user)
    {
        foreach (var fn in new[]
        {
            async () =>
            {
                foreach (var p in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []))
                {
                    await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = p });
                }
            },
            async () =>
            {
                foreach (var p in ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user })).AttachedPolicies ?? []))
                {
                    await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = user, PolicyArn = p.PolicyArn });
                }
            },
            async () =>
            {
                foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []))
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = k.AccessKeyId });
                }
            },
        })
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        try
        {
            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// A fresh IAM user with NO policy and one access key; returns (name, arn, sns client as it).
    /// </summary>
    private static async Task<(string, string, AmazonSimpleNotificationServiceClient)> MintUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = IamTags(ResTags) })).User.Arn;
        ctx.OnCleanup(() => PurgeUser(iam, name));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        var client = ctx.SnsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        return (name, arn, client);
    }
}
