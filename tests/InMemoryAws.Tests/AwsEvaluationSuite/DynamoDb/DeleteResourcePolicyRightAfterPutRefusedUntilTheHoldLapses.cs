// Translated from behavioral/dynamodb/check_delete_resource_policy_right_after_put_refused_until_the_hold_lapses.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-resource-policy-right-after-put-refused-until-the-hold-lapses</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteResourcePolicyRightAfterPutRefusedUntilTheHoldLapses
{
    private const string Check = "delete-resource-policy-right-after-put-refused-until-the-hold-lapses";

    /// <summary>The documented hold after a successful PutResourcePolicy is 15 s; the bound leaves headroom.</summary>
    private const double HoldBoundSeconds = 75.0;

    /// <summary>
    /// A DeleteResourcePolicy sent right after a successful PutResourcePolicy is refused and the
    /// policy stays attached; once the per-table hold lapses the same delete succeeds and the policy
    /// is gone.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-resource-policy-right-after-put-refused-until-the-hold-lapses")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rbphold-");

        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        var arn = created.TableDescription.TableArn;
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var document = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "OwnAccountReads",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "dynamodb:GetItem",
                ["Resource"] = arn,
            }),
        });
        var revision = await PutPolicy(ddb, arn, document);

        var (code, message) = await PolicyRefusal(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn }));
        var got = (code, FixedText(message));
        var expected = (
            "ResourceInUseException",
            "Attempt to change a resource which is still in use: Table is pending previous " +
            "resource-based policy update");
        Ensure(got == expected, $"an immediate delete after the put answered {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var held = await PollState(
            () => State(ddb, arn),
            s => s.Kind == "present" && s.Second == revision,
            60.0,
            "the put policy becoming readable after the refused delete");
        var statement = Loads(held.Third!)["Statement"]![0]!;
        Ensure(
            statement["Sid"]?.GetValue<string>() == "OwnAccountReads",
            $"the refused delete left a policy whose first statement is {Py.Repr(Repr(statement))}");

        var clock = FidelityTime.StartNew();
        DeleteResourcePolicyResponse removed;
        while (true)
        {
            try
            {
                removed = await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn });
                break;
            }
            catch (ResourceInUseException ex)
            {
                if (clock.Elapsed.TotalSeconds > HoldBoundSeconds)
                {
                    throw new FidelityAssertionException(
                        $"DeleteResourcePolicy was still refused {HoldBoundSeconds:0}s after the put: {Py.Repr((ex.ErrorCode, ex.Message))}", ex);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        Ensure(
            removed.RevisionId == revision,
            $"the delete reported revision {Py.Repr(removed.RevisionId)}, expected the put's {Py.Repr(revision)}");

        var gone = await PollState(() => State(ddb, arn), s => s.Kind == "absent", 60.0, "the deleted policy disappearing");
        var after = (gone.Second, FixedText(gone.Third ?? string.Empty));
        var wantGone = ("PolicyNotFoundException", "Resource-based policy not found for the provided ResourceArn");
        Ensure(after == wantGone, $"GetResourcePolicy after the delete answered {Py.Repr(after)}");
    }

    private sealed record PolicyState(string Kind, string? Second, string? Third)
    {
        public override string ToString() => Py.Repr((Kind, Second, Third));
    }

    /// <summary>(code, message) of the error the call raises; a success is itself a failure.</summary>
    private static async Task<(string?, string)> PolicyRefusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail($"the request was expected to be refused, yet it returned {Py.Repr(answer)}");
        }

        return (error.Code, error.Message ?? string.Empty);
    }

    /// <summary>Delete the table, waiting out a pending policy change, then wait until it is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await ddb.DeleteTableAsync(name);
                break;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>PutResourcePolicy, retried while the freshly active table still reports itself in use.</summary>
    private static async Task<string> PutPolicy(IAmazonDynamoDB ddb, string arn, string document)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = document })).RevisionId;
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }
    }

    private static async Task<PolicyState> PollState(Func<Task<PolicyState>> read, Func<PolicyState, bool> done, double budgetSeconds, string what)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"{what} never held within {budgetSeconds:0}s; last read {value}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.5));
        }
    }

    private static async Task<PolicyState> State(IAmazonDynamoDB ddb, string arn)
    {
        var (got, error) = await FidelityContext.Capture(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
        return error is null
            ? new PolicyState("present", got!.RevisionId, got.Policy)
            : new PolicyState("absent", error.Code, error.Message ?? string.Empty);
    }

    /// <summary>The message up to its final ': ', where AWS appends the resource the request named.</summary>
    private static string FixedText(string message)
    {
        var at = message.LastIndexOf(": ", StringComparison.Ordinal);
        Ensure(at >= 0 && at + 2 < message.Length, $"the message {Py.Repr(message)} carries no trailing resource name");
        return message[..at];
    }
}
