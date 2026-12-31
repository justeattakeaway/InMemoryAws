// Translated from behavioral/sqs/check_e2e_permission_boundary_then_revoke.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.e2e-permission-boundary-then-revoke</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2ePermissionBoundaryThenRevoke
{
    private const string DenialMessage = "User: arn:aws:iam::{account}:user/{user} is not authorized to perform: sqs:sendmessage on resource: {queue_arn} because no identity-based policy allows the sqs:sendmessage action";

    /// <summary>
    /// A same-account IAM user is denied SendMessage until granted, and denied again after revoke. The
    /// grant is AddPermission plus an identity policy allowing sqs:SendMessage, the revoke removes both;
    /// the denials before and after carry the exact AccessDenied message and land no message.
    /// </summary>
    [Test]
    [DisplayName("sqs.e2e-permission-boundary-then-revoke")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var iam = ctx.Iam;
        var accountId = ctx.Account;

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-behav-permq-") })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }));

        var userName = FidelityContext.UniqueName("sim2real-behav-permuser-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));

        var lowPrivCreds = new BasicAWSCredentials(accessKeyId, key.SecretAccessKey);
        var lowPrivSqs = ctx.Client(credentials: lowPrivCreds);
        var lowPrivSts = ctx.StsClient(credentials: lowPrivCreds);

        // wait for the freshly-created IAM credentials to become usable (well-known
        // IAM eventual-consistency window for new access keys)
        await WaitForCredentials(lowPrivSts, timeoutS: 30.0);

        var queueArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];
        var expectedDenial = DenialMessage.Replace("{account}", accountId, StringComparison.Ordinal).Replace("{user}", userName, StringComparison.Ordinal).Replace("{queue_arn}", queueArn, StringComparison.Ordinal);

        // Before any grant: this identity has neither an identity policy nor a
        // resource policy allowing it, so it must be denied.
        var bodyBefore = "before-grant";
        var error = await ClientError(() => lowPrivSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = bodyBefore }));
        Ensure(error.ErrorCode == "AccessDenied", $"expected AccessDenied before grant, got {Py.Repr(error.ErrorCode)}");
        Ensure(error.Message == expectedDenial, $"expected the denial message {Py.Repr(expectedDenial)} before grant, got {Py.Repr(error.Message)}");
        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 1, WaitTimeSeconds = 2 });
        Ensure((resp.Messages ?? []).Count == 0, "denied send somehow still landed a message");

        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = queueUrl,
            Label = "sim2realGrantSend",
            AWSAccountIds = [accountId],
            Actions = ["SendMessage"],
        });
        // Some accounts enforce that a same-account IAM principal also needs an
        // explicit identity-based allow alongside the queue's resource policy
        // (belt-and-suspenders access control) -- grant that too so the *combined*
        // grant/revoke lifecycle (queue policy + identity policy) is what's under
        // test, matching how this is done in practice.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = "sim2realAllowSend",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:SendMessage", ["Resource"] = queueArn }),
            }),
        });

        var bodyAfter = "after-grant";
        var (delivered, lastCode) = await PollUntilSendSucceeds(lowPrivSqs, queueUrl, bodyAfter, timeoutS: 150.0);

        string? policy = null;
        if (!delivered)
        {
            policy = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["Policy"] })).Attributes ?? []).GetValueOrDefault("Policy");
            var whoami = await lowPrivSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            Ensure(
                delivered,
                $"grantee's SendMessage never succeeded after AddPermission (last error code: {Py.Repr(lastCode)}); queue policy={Py.Repr(policy)}; grantee identity={Py.Repr(whoami)}");
        }

        Message? granted = null;
        var deadline = FidelityTime.Monotonic() + 15.0;

        Message m;
        while (FidelityTime.Monotonic() < deadline && granted is null)
        {
            resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 1, WaitTimeSeconds = 3 });

            foreach (var mItem in (resp.Messages ?? []))
            {
                m = mItem;
                if (m.Body == bodyAfter)
                {
                    granted = m;
                }
                else
                {
                    await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = queueUrl, ReceiptHandle = m.ReceiptHandle });
                }
            }
        }

        Ensure(granted is not null, "granted message was never observed on the queue");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = queueUrl, ReceiptHandle = granted!.ReceiptHandle });

        await sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = queueUrl, Label = "sim2realGrantSend" });
        await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = "sim2realAllowSend" });

        var bodyRevoked = "after-revoke";
        var revokedOk = await PollUntilSendDenied(lowPrivSqs, queueUrl, bodyRevoked, timeoutS: 300.0);

        if (!revokedOk)
        {
            policy = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["Policy"] })).Attributes ?? []).GetValueOrDefault("Policy");
            var userPolicies = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = userName })).PolicyNames ?? []);
            Ensure(
                revokedOk,
                $"grantee's SendMessage still succeeds after RemovePermission; queue policy={Py.Repr(policy)}; remaining inline user policies={Py.Repr(userPolicies)}");
        }

        // revocation propagation is not instantaneous -- some sends made *during* the
        // poll above (before access was fully revoked) may have legitimately
        // succeeded and landed on the queue. Drain those known-stale messages, then
        // issue one fresh send with a brand-new body and confirm it is denied and
        // never lands, proving the post-revocation steady state is truly blocked.
        var drainDeadline = FidelityTime.Monotonic() + 10.0;

        while (FidelityTime.Monotonic() < drainDeadline)
        {
            resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
            var msgs = (resp.Messages ?? []);

            if (msgs.Count == 0)
            {
                break;
            }

            foreach (var mItem in msgs)
            {
                m = mItem;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = queueUrl, ReceiptHandle = m.ReceiptHandle });
            }
        }

        var bodyFinal = "after-revoke-steady-state";
        var final = await ClientError(() => lowPrivSqs.SendMessageAsync(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = bodyFinal }));
        Ensure(final.ErrorCode == "AccessDenied", $"expected steady-state AccessDenied post-revocation, got {Py.Repr(final.ErrorCode)}");
        Ensure(
            final.Message == expectedDenial,
            $"expected the denial message {Py.Repr(expectedDenial)} post-revocation, got {Py.Repr(final.Message)}");
        resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 1, WaitTimeSeconds = 2 });
        Ensure(!((resp.Messages ?? []).Any(m => m.Body == bodyFinal)), "a message sent after revocation still landed in the queue");
    }

    /// <summary>
    /// The botocore Error dict of a rejected call; an unexpected success raises.
    /// </summary>
    private static async Task<AmazonServiceException> ClientError(Func<Task<SendMessageResponse>> fn)
    {
        SendMessageResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException e)
        {
            return e;
        }

        throw Fail($"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
    }

    private static async Task WaitForCredentials(AmazonSecurityTokenServiceClient stsClient, double timeoutS = 30.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException e)
            {
                lastCode = e.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            }
        }

        throw Fail($"IAM credentials never became usable (last error: {lastCode})");
    }

    private static async Task<(bool, object?)> PollUntilSendSucceeds(AmazonSQSClient sqsClient, string queueUrl, string body, double timeoutS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await sqsClient.SendMessageAsync(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = body });
                return (true, null);
            }
            catch (AmazonServiceException e)
            {
                lastCode = e.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
            }
        }

        return (false, lastCode);
    }

    private static async Task<bool> PollUntilSendDenied(AmazonSQSClient sqsClient, string queueUrl, string body, double timeoutS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await sqsClient.SendMessageAsync(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = body });
            }
            catch (AmazonServiceException e)
            {
                if (e.ErrorCode == "AccessDenied")
                {
                    return true;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5.0));
        }

        return false;
    }
}
