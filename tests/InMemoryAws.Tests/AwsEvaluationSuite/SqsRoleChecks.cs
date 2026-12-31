using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the SQS checks that call a queue as a role share: making the role, assuming it, and waiting for
/// a policy to take effect. The Python files each inline the same helpers. Import with <c>using static</c>.
/// </summary>
public static class SqsRoleChecks
{
    /// <summary><c>_create_role</c>: a role the account's own principals may assume, as (name, ARN).</summary>
    public static async Task<(string Name, string Arn)> CreateRole(FidelityContext ctx, string account, string check, string? team = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-sqsrole-");
        var trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        List<IamTag> tags = [new IamTag { Key = "sim2real", Value = check }];
        if (team is not null)
        {
            tags.Add(new IamTag { Key = "sim2real-team", Value = team });
        }

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = IamFidelity.Dumps(trust),
            Tags = tags,
        });
        ctx.OnCleanup(() => DeleteRole(iam, name));
        return (name, $"arn:aws:iam::{account}:role/{name}");
    }

    /// <summary><c>_delete_role</c>.</summary>
    public static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        ArgumentNullException.ThrowIfNull(iam);
        foreach (var policyName in (await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? [])
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = policyName });
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
    }

    /// <summary><c>_assume</c>: session credentials for the role; AssumeRole retries only while the new trust propagates.</summary>
    public static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, string session)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sts = ctx.Sts;
        var deadline = FidelityTime.Monotonic() + 90.0;
        while (true)
        {
            try
            {
                return (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session })).Credentials;
            }
            catch (AmazonServiceException exc) when (exc.ErrorCode == "AccessDenied" && FidelityTime.Monotonic() <= deadline)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary>
    /// <c>_set_policy</c>: SetQueueAttributes(Policy). SQS refuses a principal IAM has not finished propagating
    /// with InvalidAttributeValue, so that one refusal is retried, bounded.
    /// </summary>
    public static async Task SetPolicy(AmazonSQSClient sqs, string url, JsonNode? doc)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        var deadline = FidelityTime.Monotonic() + 90.0;
        while (true)
        {
            try
            {
                await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
                {
                    QueueUrl = url,
                    Attributes = new Dictionary<string, string> { ["Policy"] = IamFidelity.Dumps(doc) },
                });
                return;
            }
            catch (AmazonServiceException exc) when (exc.ErrorCode == "InvalidAttributeValue" && FidelityTime.Monotonic() <= deadline)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary><c>_until_allowed</c>: calls <paramref name="fn"/> until it stops raising AccessDenied (policy propagation), bounded.</summary>
    public static async Task<T> UntilAllowed<T>(Func<Task<T>> fn, double timeoutS = 120.0, double intervalS = 3.0)
    {
        ArgumentNullException.ThrowIfNull(fn);
        var deadline = FidelityTime.Monotonic() + timeoutS;
        while (true)
        {
            string last;
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc) when (exc.ErrorCode == "AccessDenied")
            {
                last = exc.ErrorCode;
            }
            catch (NotYetException)
            {
                last = "no message yet";
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"call never became allowed within {timeoutS}s (last={Py.Repr(last)})");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary><c>_role_receive</c>: one message, or "not yet" for <see cref="UntilAllowed"/> to retry.</summary>
    public static async Task<Message> RoleReceive(AmazonSQSClient roleSqs, string url)
    {
        ArgumentNullException.ThrowIfNull(roleSqs);
        var received = await roleSqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2 });
        return received.Messages is [var message, ..] ? message : throw new NotYetException();
    }

    /// <summary><c>_receive_one</c>: polls the queue for one message, held for <paramref name="visibility"/> seconds.</summary>
    public static async Task<Message> ReceiveOne(AmazonSQSClient sqs, string url, int visibility, double timeoutS = 60.0)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        var message = await Poll(
            async () => (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 1,
                WaitTimeSeconds = 2,
                VisibilityTimeout = visibility,
                MessageSystemAttributeNames = ["ApproximateReceiveCount"],
            })).Messages?.FirstOrDefault(),
            m => m is not null,
            timeoutS);
        return message!;
    }

    /// <summary><c>_poll</c>: probes until <paramref name="predicate"/> holds.</summary>
    public static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS = 2.0)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(predicate);
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T? last = default;
        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();
            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s (last={Py.Repr(last)})");
    }

    /// <summary><c>_error</c>: the error <paramref name="fn"/> raises. An unexpected success raises too, naming what came back.</summary>
    public static async Task<AmazonServiceException> Error<T>(Func<Task<T>> fn)
    {
        ArgumentNullException.ThrowIfNull(fn);
        T result;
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

    /// <summary><c>_denied</c>: SQS's refusal of a caller no identity policy allows.</summary>
    public static string Denied(string caller, string action, string queueArn) =>
        $"User: {caller} is not authorized to perform: sqs:{action} on resource: {queueArn} because no identity-based policy allows the sqs:{action} action";

    /// <summary>The checks' <c>_NotYet</c>: a permitted receive that found no message.</summary>
    private sealed class NotYetException : Exception;
}
