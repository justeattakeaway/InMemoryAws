// Translated from behavioral/sqs/check_add_permission_naming_the_own_account_leaves_a_policyless_role_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.add-permission-naming-the-own-account-leaves-a-policyless-role-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class AddPermissionNamingTheOwnAccountLeavesAPolicylessRoleDenied
{
    private const string Check = "add-permission-naming-the-own-account-leaves-a-policyless-role-denied";

    private const string Session = "sqs-account-grant";
    private const int Retries = 10;

    /// <summary>
    /// AddPermission naming the queue's own account delegates to IAM: a role with no identity policy stays
    /// AccessDenied on SendMessage and nothing lands, while a statement naming the role admits it; once the
    /// role's own policy allows SendMessage, the account grant lets the same session send. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_principal.html
    /// </summary>
    [Test]
    [DisplayName("sqs.add-permission-naming-the-own-account-leaves-a-policyless-role-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;
        var account = ctx.Account;

        var roleName = FidelityContext.UniqueName("sim2real-acctgrant-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        var (delegatedUrl, delegatedArn) = await NewQueue(ctx, sqs, "sim2real-acctgrant-acct-");
        var (namedUrl, namedArn) = await NewQueue(ctx, sqs, "sim2real-acctgrant-role-");

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = delegatedUrl,
            Label = "own-account-send",
            AWSAccountIds = [account],
            Actions = ["SendMessage"],
        });
        var stored = JsonNode.Parse(
            ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = delegatedUrl, AttributeNames = ["Policy"] })).Attributes ?? [])["Policy"]);
        var principals = stored!["Statement"]!.AsArray().Select(s => s!["Principal"]).ToList();
        Ensure(
            Py.Equal(principals, new List<JsonNode?> { new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" } }),
            $"AddPermission stored principals {Py.Repr(principals)}, expected the account root principal only");

        var rolePolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "role-send",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = namedArn,
            }),
        });
        // A queue policy naming a role is refused until the new role is visible to SQS.
        await OncePropagated(
            () => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
            {
                QueueUrl = namedUrl,
                Attributes = new Dictionary<string, string> { ["Policy"] = rolePolicy },
            }),
            "InvalidAttributeValue");

        var roleSqs = ctx.Client(credentials: await SessionCreds(ctx, roleArn));

        // Positive control: a statement naming the role itself needs no identity policy in the same account.
        await OncePropagated(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = namedUrl, MessageBody = "via-role-statement" }));
        var namedBodies = await VisibleBodies(sqs, namedUrl);
        Ensure(
            namedBodies.SequenceEqual(["via-role-statement"]),
            $"the role-statement queue held {Py.Repr(namedBodies)}, expected ['via-role-statement']");

        var err = await Refusal(() => roleSqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = delegatedUrl,
            MessageBody = "via-account-grant",
        }));
        Ensure(err.ErrorCode == "AccessDenied", $"a policyless role sending under an account grant got code {Py.Repr(err.ErrorCode)}");
        var msg = err.Message;
        Ensure(
            msg.StartsWith("User: ", StringComparison.Ordinal) && msg.Contains(" is not authorized to perform: sqs:sendmessage on resource: ", StringComparison.Ordinal) && msg.EndsWith(" because no identity-based policy allows the sqs:sendmessage action", StringComparison.Ordinal),
            "the account-grant refusal did not name the sendmessage action and the missing identity-based policy");
        var leaked = await VisibleBodies(sqs, delegatedUrl);
        Ensure(leaked.Count == 0, $"the refused send still left {Py.Repr(leaked)} on the account-grant queue");

        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "send-to-delegated-queue",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:SendMessage", ["Resource"] = delegatedArn }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "send-to-delegated-queue" }),
            "NoSuchEntity"));

        await OncePropagated(() => roleSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = delegatedUrl, MessageBody = "via-account-grant" }));
        var delivered = await VisibleBodies(sqs, delegatedUrl);
        Ensure(
            delivered.SequenceEqual(["via-account-grant"]),
            $"after the identity policy allowed it, the account-grant queue held {Py.Repr(delivered)}, expected ['via-account-grant']");
    }

    /// <summary>
    /// The error `fn` raises; a call that succeeds fails the check, naming its result.
    /// </summary>
    private static async Task<AmazonServiceException> Refusal(Func<Task<SendMessageResponse>> fn)
    {
        SendMessageResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
    }

    /// <summary>
    /// `fn()` once IAM or queue-policy propagation stops it answering `code`; bounded, backing off.
    /// </summary>
    private static async Task<T> OncePropagated<T>(Func<Task<T>> fn, string code = "AccessDenied")
    {
        var delay = 1.0;
        var attempt = 0;

        while (true)
        {
            attempt += 1;

            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || attempt >= Retries)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 20.0);
        }
    }

    private static async Task<AWSCredentials> SessionCreds(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;
        Credentials c = (await OncePropagated(() => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session }))).Credentials;
        return c;
    }

    private static async Task<(string, string)> NewQueue(FidelityContext ctx, AmazonSQSClient sqs, string prefix)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName(prefix),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        return (url, arn);
    }

    private static async Task<List<string>> VisibleBodies(AmazonSQSClient sqs, string url)
    {
        var msgs = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? []);
        return msgs.Select(m => m.Body).ToList();
    }
}
