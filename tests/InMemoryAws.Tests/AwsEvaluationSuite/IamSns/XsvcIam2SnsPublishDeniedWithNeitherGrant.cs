// Translated from behavioral/iam__sns/check_xsvc_iam_2_sns_publish_denied_with_neither_grant.py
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

/// <summary>iam__sns.xsvc-iam-2-sns-publish-denied-with-neither-grant</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcIam2SnsPublishDeniedWithNeitherGrant
{
    private const string Check = "xsvc-iam-2-sns-publish-denied-with-neither-grant";

    // Tags that attribute any leftover resource to this check.
    private static readonly List<SnsTag> ResTags =
    [
        new SnsTag { Key = "sim2real", Value = "true" },
        new SnsTag { Key = "sim2real:check", Value = Check },
    ];

    /// <summary>
    /// A topic-policy grant or an identity-policy grant each lets a user Publish, while a user with neither
    /// is refused AuthorizationError on the same topic: the two positives are the controls.
    /// </summary>
    [Test]
    [DisplayName("iam__sns.xsvc-iam-2-sns-publish-denied-with-neither-grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sns = ctx.Sns;

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Tags = ResTags,
            Name = FidelityContext.UniqueName("sim2real-xsvc-sns-nn-"),
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));

        var (resUser, resArn, asRes) = await MintUser(ctx, iam, "sim2real-xsvc-sns-rp-");
        var (idUser, idArn, asId) = await MintUser(ctx, iam, "sim2real-xsvc-sns-id-");
        var (noneUser, noneArn, asNone) = await MintUser(ctx, iam, "sim2real-xsvc-sns-no-");

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = idUser,
            PolicyName = "publish-this-topic",
            PolicyDocument = Policy(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sns:Publish", ["Resource"] = topic }),
        });
        var topicPolicy = Policy(new JsonObject
        {
            ["Sid"] = "OnlyTheResourcePolicyUser",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = resArn },
            ["Action"] = "sns:Publish",
            ["Resource"] = topic,
        });
        await Settle(
            () => Outcome(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
            {
                TopicArn = topic,
                AttributeName = "Policy",
                AttributeValue = topicPolicy,
            })),
            "OK",
            description: "SetTopicAttributes naming the resource-policy user",
            streak: 1);

        async Task<string> Publish(AmazonSimpleNotificationServiceClient client)
        {
            return await Outcome(() => client.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"probe-{Guid.NewGuid()}" }));
        }

        // (Error.Code, Error.Message) of a refused Publish; a successful Publish fails the check.
        async Task<(string, string)> Refusal(AmazonSimpleNotificationServiceClient client)
        {
            try
            {
                await client.PublishAsync(new PublishRequest { TopicArn = topic, Message = $"probe-{Guid.NewGuid()}" });
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                return (err.ErrorCode, err.Message);
            }

            throw Fail("Publish by the user with neither grant succeeded");
        }

        var wantRefusal = ("AuthorizationError", $"User: {noneArn} is not authorized to perform: SNS:Publish on resource: {topic} because no identity-based policy allows the SNS:Publish action");

        // Positive controls first: both halves of the union work on this exact wiring.
        await Settle(() => Publish(asRes), "OK", description: "Publish by the topic-policy-only user");
        await Settle(() => Publish(asId), "OK", description: "Publish by the identity-policy-only user");

        // The negative: neither grant. Settle on the exact code (outlasting InvalidClientTokenId),
        // then hold it while the positives keep succeeding in between.
        await Settle(() => Publish(asNone), "AuthorizationError", description: "Publish by a user with neither an identity nor a topic-policy grant");

        foreach (var i in Enumerable.Range(0, 3))
        {
            var trio = (await Publish(asRes), await Publish(asId), await Refusal(asNone));
            Ensure(
                trio == ("OK", "OK", wantRefusal),
                $"sample {i}: (topic-policy user, identity user, neither) were {Py.Repr(trio)}; expected ('OK', 'OK', {Py.Repr(wantRefusal)})");
        }

        // The refused user really is ungranted on both sides, and nothing was changed to get here.
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = noneUser })).PolicyNames ?? []).Count == 0,
            "neither-user grew a policy");
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = resUser })).PolicyNames ?? []).Count == 0,
            "topic-policy user grew a policy");
        var stored = JsonNode.Parse(
            ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? [])["Policy"]);
        var principals = stored!["Statement"]!.AsArray().Select(s => s?["Principal"]).ToList();
        Ensure(
            Py.Equal(principals, new List<JsonNode?> { new JsonObject { ["AWS"] = resArn } }),
            $"the topic policy must name only the resource-policy user; principals were {Py.Repr(principals)}");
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
    private static async Task<string> Outcome<T>(Func<Task<T>> fn)
    {
        var code = await ErrorCode(fn);
        return code == "UNEXPECTED_SUCCESS" ? "OK" : code;
    }

    /// <summary>
    /// Poll until probe() returns `want` on `streak` CONSECUTIVE calls. IAM is eventually consistent and
    /// exposes no API that reports a key or a grant as effective, so the operation is its own observable.
    /// Settling on the EXACT outcome means a not-yet-live access key (InvalidClientTokenId) can never be
    /// read as the authorization verdict.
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

    private static string Policy(params JsonNode?[] statements)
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
