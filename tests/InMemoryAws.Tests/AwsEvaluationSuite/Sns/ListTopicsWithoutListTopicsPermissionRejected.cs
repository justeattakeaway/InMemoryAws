// Translated from behavioral/sns/check_list_topics_without_list_topics_permission_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.list-topics-without-list-topics-permission-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListTopicsWithoutListTopicsPermissionRejected
{
    private const string Tag = "list-topics-permission";
    private const string ListPolicy = "may-list-topics";
    private const string ReadPolicy = "may-read-own-topic";

    /// <summary>
    /// ListTopics is refused AuthorizationError for a role whose policies no longer allow sns:ListTopics,
    /// while its other grant still works, and lists again once the grant returns.
    /// </summary>
    [Test]
    [DisplayName("sns.list-topics-without-list-topics-permission-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var name = FidelityContext.UniqueName("sim2real-snslist-");

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Tags = [new SnsTag { Key = "sim2real", Value = Tag }] })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }), "NotFound"));

        var partition = topic.Split(":").ToList()[1];
        var creds = await RoleSession(ctx, iam, sts, name, partition);
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = name,
            PolicyName = ReadPolicy,
            PolicyDocument = Allow("sns:GetTopicAttributes", topic),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = ReadPolicy }),
            "NoSuchEntity"));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = name,
            PolicyName = ListPolicy,
            PolicyDocument = Allow("sns:ListTopics", "*"),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = ListPolicy }),
            "NoSuchEntity"));
        var asRole = ctx.SnsClient(credentials: creds);

        Ensure((await UntilListed(asRole, topic)).Contains(topic), "the granted role must list its own topic");

        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = ListPolicy });
        var (code, message) = await UntilRefused(asRole);
        Ensure(code == "AuthorizationError", $"ListTopics without the grant gave code {Py.Repr(code)}");
        // The caller's session ARN and the account-scoped resource ARN between these parts vary by run.
        Ensure(
            message.StartsWith("User: arn:", StringComparison.Ordinal) && message.EndsWith(" because no identity-based policy allows the SNS:ListTopics action", StringComparison.Ordinal),
            $"ListTopics without the grant gave message {Py.Repr(message)}");
        Ensure(
            message.Contains(" is not authorized to perform: SNS:ListTopics on resource: arn:", StringComparison.Ordinal),
            $"the refusal must name the SNS:ListTopics action, got {Py.Repr(message)}");

        var kept = ((await asRole.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? [])["TopicArn"];
        Ensure(kept == topic, $"the role's remaining grant read back {Py.Repr(kept)}, not its topic");

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = name,
            PolicyName = ListPolicy,
            PolicyDocument = Allow("sns:ListTopics", "*"),
        });
        Ensure((await UntilListed(asRole, topic)).Contains(topic), "restoring the grant must let the role list");
    }

    private static string Allow(string action, string resource)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = resource }),
        });
    }

    /// <summary>
    /// A role this account may assume, with no policy yet; returns its session's client creds.
    /// </summary>
    private static async Task<AWSCredentials> RoleSession(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, AmazonSecurityTokenServiceClient sts, string name, string partition)
    {
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Tag }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));

        AssumeRoleResponse outValue = default!;
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                outValue = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "lister" });
                break;
            }
            catch (AmazonServiceException exc)
            {
                // A new role's trust policy takes a few seconds to become assumable.
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        var creds = outValue.Credentials;
        return creds;
    }

    private static async Task<HashSet<string>> TopicArns(AmazonSimpleNotificationServiceClient sns)
    {
        var found = new HashSet<string>();
        await foreach (var page in sns.Paginators.ListTopics(new ListTopicsRequest()).Responses)
        {
            foreach (var t in (page.Topics ?? []))
            {
                found.Add(t.TopicArn);
            }
        }

        return found;
    }

    /// <summary>
    /// Bounded retry while a granted permission propagates; returns the listed topic ARNs.
    /// </summary>
    private static async Task<HashSet<string>> UntilListed(AmazonSimpleNotificationServiceClient sns, string own)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                var arns = await TopicArns(sns);

                if (arns.Contains(own))
                {
                    return arns;
                }
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AuthorizationError")
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail("the role's ListTopics never listed its own topic after the grant");
    }

    /// <summary>
    /// Bounded retry while a removed permission propagates; returns the refusal (code, message).
    /// </summary>
    private static async Task<(string, string)> UntilRefused(AmazonSimpleNotificationServiceClient sns)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                await TopicArns(sns);
            }
            catch (AmazonServiceException exc)
            {
                return (exc.ErrorCode, exc.Message);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail("ListTopics kept succeeding after the role's ListTopics grant was removed");
    }
}
