// Translated from behavioral/iam__sqs__sts/check_start_message_move_task_requires_composite_source_and_destination_permissions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSqsSts;

/// <summary>iam__sqs__sts.start-message-move-task-requires-composite-source-and-destination-permissions</summary>
[Category("AwsEvaluationSuite")]
public sealed class StartMessageMoveTaskRequiresCompositeSourceAndDestinationPermissions
{
    private const string Check = "start-message-move-task-requires-composite-source-and-destination-permissions";

    private const string Session = "sim2real-behav-smmt";
    private static readonly (string, string) TokenNotYet = ("InvalidClientTokenId", "The security token included in the request is invalid.");

    /// <summary>
    /// A role granted only sqs:StartMessageMoveTask on a DLQ is denied, naming the next missing action;
    /// granting the full composite permission set on the source and destination queues lets the identical
    /// call complete with every message moved.
    /// </summary>
    [Test]
    [DisplayName("iam__sqs__sts.start-message-move-task-requires-composite-source-and-destination-permissions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-smmt-dlq-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = dlqUrl }));
        var dlqArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = dlqUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        // Wiring a RedrivePolicy at this ARN is what makes the DLQ a dead-letter queue --
        // StartMessageMoveTask otherwise rejects the source with InvalidParameterValue.
        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-smmt-src-"),
            Attributes = new Dictionary<string, string>
            {
                ["RedrivePolicy"] = Dumps(new JsonObject { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = 2 }),
            },
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = srcUrl }));

        var dstUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-smmt-dst-"),
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = dstUrl }));
        var dstArn = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = dstUrl, AttributeNames = ["QueueArn"] })).Attributes ?? [])["QueueArn"];

        var bodies = Enumerable.Range(0, 2).Select(i => $"move-{i}").ToHashSet();

        foreach (var body in bodies)
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = dlqUrl, MessageBody = body });
        }

        var (roleName, roleArn) = await CreateRole(ctx, account);
        var caller = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        await Grant(ctx, roleName, [("sqs:StartMessageMoveTask", dlqArn)]);
        var roleCreds = await Assume(ctx, roleArn);
        await WaitForCredentialsActive(ctx, roleCreds);
        var roleSqs = ctx.Client(credentials: roleCreds);

        // baseline: StartMessageMoveTask alone on the source is not enough; AWS evaluates the
        // composite permission set and denies on the first one still missing.
        var receiveDenied = Denied(caller, "sqs:receivemessage", dlqArn);
        await ExpectError(
            () => roleSqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn, DestinationArn = dstArn }),
            receiveDenied.Item1, receiveDenied.Item2);

        // effect absent: no task was started, and the source queue still holds both messages.
        var tasks = ((await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = dlqArn })).Results ?? []);
        Ensure(Py.Equal(tasks, Array.Empty<object>()), $"expected no move tasks after the denied call, got {Py.Repr(tasks)}");
        await PollQueueCounters(sqs, dlqUrl, new Dictionary<string, string?> { ["ApproximateNumberOfMessages"] = "2" });

        // restore: the composite grant AWS actually requires -- Receive+Delete+GetAttributes on
        // the source, Send on the destination -- is what flips the identical call.
        await Grant(
            ctx,
            roleName,
            [
                ("sqs:StartMessageMoveTask", dlqArn),
                ("sqs:ReceiveMessage", dlqArn),
                ("sqs:DeleteMessage", dlqArn),
                ("sqs:GetQueueAttributes", dlqArn),
                ("sqs:SendMessage", dstArn),
            ]);
        // While the composite grant propagates, the call is denied on whichever action is not yet
        // live: exactly these refusals are retried.
        var notYet = new[]
        {
            ("sqs:startmessagemovetask", dlqArn),
            ("sqs:receivemessage", dlqArn),
            ("sqs:deletemessage", dlqArn),
            ("sqs:getqueueattributes", dlqArn),
            ("sqs:sendmessage", dstArn),
        }.Select(pair => Denied(caller, pair.Item1, pair.Item2)).ToHashSet();
        var resp = await UntilAllowed(
            () => roleSqs.StartMessageMoveTaskAsync(new StartMessageMoveTaskRequest { SourceArn = dlqArn, DestinationArn = dstArn }),
            notYet);
        Ensure(!string.IsNullOrEmpty(resp.TaskHandle), $"the fully-granted call returned no TaskHandle: {Py.Repr(resp)}");

        var task = await PollTaskTerminal(sqs, dlqArn, timeoutS: 120.0);
        Ensure(task?.Status == "COMPLETED", $"the move task ended as {Py.Repr(task)}, expected COMPLETED");
        Ensure(task?.ApproximateNumberOfMessagesMoved == 2, $"expected both messages moved, task reported {Py.Repr(task)}");

        await PollQueueCounters(sqs, dstUrl, new Dictionary<string, string?> { ["ApproximateNumberOfMessages"] = "2" });
        var movedBodies = await ReceiveAllBodies(sqs, dstUrl, bodies.Count);
        Ensure(movedBodies.SetEquals(bodies), $"expected {Py.Repr(bodies)} on the destination, got {Py.Repr(movedBodies)}");
    }

    private static (string, string) Pair(AmazonServiceException exc) => (exc.ErrorCode, exc.Message);

    /// <summary>
    /// The exact (code, message) real SQS returns for a principal with no identity grant.
    /// </summary>
    private static (string, string) Denied(string callerArn, string action, string resourceArn)
    {
        return ("AccessDenied", $"User: {callerArn} is not authorized to perform: {action} on resource: {resourceArn} because no identity-based policy allows the {action} action");
    }

    /// <summary>
    /// Assert `fn()` raises exactly `(code, message)`.
    /// </summary>
    private static async Task ExpectError<T, T2>(Func<Task<StartMessageMoveTaskResponse>> fn, T code, T2 message)
    {
        StartMessageMoveTaskResponse result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            var got = Pair(exc);
            Ensure(Py.Equal(got, (code, message)), $"expected {Py.Repr((code, message))}, got {Py.Repr(got)}");
            return;
        }

        throw Fail($"expected {Py.Str(code)} but the call succeeded: {Py.Repr(result)}");
    }

    private static async Task<(string, string)> CreateRole(FidelityContext ctx, string account)
    {
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-smmtrole-");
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
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DeleteRole(iam, name));
        return (name, $"arn:aws:iam::{account}:role/{name}");
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var policyName in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []))
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = policyName });
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
    }

    /// <summary>
    /// Replace the role's one inline policy with an Allow statement per (action, resource) pair.
    /// </summary>
    private static async Task Grant(FidelityContext ctx, string roleName, List<(string, string)> actionResourcePairs)
    {
        var iam = ctx.Iam;
        var statements = actionResourcePairs.Select(pair => new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = pair.Item1,
            ["Resource"] = pair.Item2,
        }).ToList();
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-grant",
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements) }),
        });
    }

    /// <summary>
    /// Session credentials for `role_arn`; AssumeRole retries only the exact denial a new role's trust
    /// answers while it propagates.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;
        var me = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var notYet = ("AccessDenied", $"User: {me} is not authorized to perform: sts:AssumeRole on resource: {roleArn}");
        var deadline = FidelityTime.Monotonic() + 90.0;

        Credentials c = default!;
        while (true)
        {
            try
            {
                c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (Pair(exc) != notYet || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            }
        }

        return c;
    }

    /// <summary>
    /// Block until the assumed session itself authenticates (distinct from its authorization), retrying
    /// only the exact refusal of a token STS has not yet propagated.
    /// </summary>
    private static async Task WaitForCredentialsActive(FidelityContext ctx, AWSCredentials creds, double timeoutS = 60.0, double intervalS = 3.0)
    {
        var sts = ctx.StsClient(credentials: creds);
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (Pair(exc) != TokenNotYet || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// Call `fn` until it stops raising one of the exact `not_yet` denials, bounded.
    /// </summary>
    private static async Task<StartMessageMoveTaskResponse> UntilAllowed(Func<Task<StartMessageMoveTaskResponse>> fn, HashSet<(string, string)> notYet, double timeoutS = 120.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!notYet.Contains(Pair(exc)) || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// The bodies of `n` messages, collected across as many ReceiveMessage calls as it takes.
    /// </summary>
    private static async Task<HashSet<string>> ReceiveAllBodies(AmazonSQSClient sqs, string queueUrl, int n, double timeoutS = 60.0)
    {
        var bodies = new HashSet<string>();
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (bodies.Count < n && FidelityTime.Monotonic() < deadline)
        {
            foreach (var m in ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = queueUrl,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
            })).Messages ?? []))
            {
                bodies.Add(m.Body);
            }
        }

        Ensure(bodies.Count == n, $"received {bodies.Count} of {n} expected bodies within {timeoutS}s");
        return bodies;
    }

    /// <summary>
    /// Poll GetQueueAttributes until every named counter equals its expected string value.
    /// </summary>
    private static async Task<Dictionary<string, string>> PollQueueCounters(AmazonSQSClient sqs, string queueUrl, Dictionary<string, string?> expected, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            var attrs = ((await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = queueUrl,
                AttributeNames = expected.Keys.ToList(),
            })).Attributes ?? []);
            var observed = expected.Keys.ToDictionary(name => name, name => attrs.GetValueOrDefault(name));

            if (Py.Equal(observed, expected))
            {
                return attrs;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"queue counters never reached {Py.Repr(expected)}; last observed {Py.Repr(observed)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// Poll ListMessageMoveTasks for a terminal status whose moved counter has caught up to the total; a
    /// COMPLETED status can briefly precede its own counter settling.
    /// </summary>
    private static async Task<ListMessageMoveTasksResultEntry?> PollTaskTerminal(AmazonSQSClient sqs, string sourceArn, double timeoutS = 120.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        ListMessageMoveTasksResultEntry? last = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            var results = ((await sqs.ListMessageMoveTasksAsync(new ListMessageMoveTasksRequest { SourceArn = sourceArn })).Results ?? []);

            if (results.Count > 0)
            {
                last = results[0];
                var status = last?.Status;

                if (status == "COMPLETED" && last?.ApproximateNumberOfMessagesMoved == last?.ApproximateNumberOfMessagesToMove)
                {
                    return last;
                }

                if (status is "FAILED" or "CANCELLED")
                {
                    return last;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"move task never reached a settled terminal status within {timeoutS}s (last={Py.Repr(last)})");
    }
}
