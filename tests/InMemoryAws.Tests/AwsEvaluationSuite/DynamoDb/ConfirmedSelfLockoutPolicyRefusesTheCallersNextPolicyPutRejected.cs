// Translated from behavioral/dynamodb/check_confirmed_self_lockout_policy_refuses_the_callers_next_policy_put_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.confirmed-self-lockout-policy-refuses-the-callers-next-policy-put-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConfirmedSelfLockoutPolicyRefusesTheCallersNextPolicyPutRejected
{
    private const string Check = "confirmed-self-lockout-policy-refuses-the-callers-next-policy-put-rejected";

    // A table's resource policy takes effect some time after the put returns; every wait below
    // polls its own condition with backoff inside this bound.
    private const double EnforceBudgetSeconds = 600.0;
    private const double HoldBudgetSeconds = 180.0;

    /// <summary>
    /// A confirmed policy that denies the caller PutResourcePolicy is enforced: the caller's next put
    /// is refused with AccessDeniedException and leaves the policy, DeleteResourcePolicy stays allowed,
    /// and once the lockout is deleted the identical put is accepted.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.confirmed-self-lockout-policy-refuses-the-callers-next-policy-put-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var caller = ctx.CallerArn;
        var table = FidelityContext.UniqueName("sim2real-lockout-");

        var created = await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTableOnceFree(ddb, table));
        var arn = created.TableDescription.TableArn;
        Ensure(
            arn == $"arn:{arn.Split(':')[1]}:dynamodb:{ctx.Region}:{ctx.Account}:table/{table}",
            $"CreateTable returned a table ARN of unexpected form: {Py.Repr(arn)}");
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var key = Item(("pk", S("probe")));
        await ddb.PutItemAsync(table, key.With(("v", S("kept"))));
        var before = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(before, key.With(("v", S("kept")))),
            $"before any policy the caller's GetItem returned {Py.Repr(before)}");

        // GetItem is denied beside PutResourcePolicy so that its refusal shows the policy is in force.
        var lockout = Policy(arn, caller, "Deny", "dynamodb:PutResourcePolicy", "dynamodb:GetItem");
        ctx.OnCleanup(async () =>
        {
            try
            {
                await WhileHeld(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn }), HoldBudgetSeconds);
            }
            catch (PolicyNotFoundException)
            {
            }
        });
        var lockedRev = Revision(await PutPolicy(lockout));

        Task<PutResourcePolicyResponse> PutPolicy(string policy) => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = arn, Policy = policy, ConfirmRemoveSelfResourceAccess = true,
        });

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(EnforceBudgetSeconds);
        var pause = 2.0;
        (string? Code, string? Message) gotRead;
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => ddb.ConsistentItem(table, key));
            if (error is not null)
            {
                gotRead = error.CodeAndMessage();
                break;
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"the Deny on dynamodb:GetItem was not enforced within {Py.Repr(EnforceBudgetSeconds)}s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }

        var wantRead = (
            "AccessDeniedException",
            $"User: {caller} is not authorized to perform: dynamodb:GetItem on resource: {arn} " +
            "with an explicit deny in a resource-based policy");
        Ensure(gotRead == wantRead, $"the denied GetItem answered {Py.Repr(gotRead)}, expected {Py.Repr(wantRead)}");

        var replacement = Policy(arn, caller, "Allow", "dynamodb:GetItem");
        var gotPut = await WhileHeld(() => RefusedUnlessHeld(() => PutPolicy(replacement)), HoldBudgetSeconds);
        var wantPut = (
            "AccessDeniedException",
            $"User: {caller} is not authorized to perform: dynamodb:PutResourcePolicy on resource: " +
            $"{arn} with an explicit deny in a resource-based policy");
        Ensure(
            gotPut.CodeAndMessage() == wantPut,
            $"the locked-out caller's PutResourcePolicy answered {Py.Repr(gotPut.CodeAndMessage())}, expected {Py.Repr(wantPut)}");
        var held = await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn });
        Ensure(
            held.RevisionId == lockedRev && (string?)FirstStatement(held.Policy)["Effect"] == "Deny",
            $"the refused put changed the attached policy: revision {Py.Repr(held.RevisionId == lockedRev)}, " +
            $"document {Py.Repr(held.Policy)}");

        await WhileHeld(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn }), HoldBudgetSeconds);

        // The identical put is retried while the deleted Deny is still in force, then must land.
        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(EnforceBudgetSeconds);
        pause = 2.0;
        string newRev;
        while (true)
        {
            var (answer, error) = await FidelityContext.Capture(() => PutPolicy(replacement));
            if (error is null)
            {
                newRev = Revision(answer!);
                break;
            }

            if (error.Code is not ("AccessDeniedException" or "ResourceInUseException"))
            {
                throw error.Exception;
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"PutResourcePolicy stayed refused ({error.Code}) {Py.Repr(EnforceBudgetSeconds)}s after the " +
                "lockout policy was deleted");
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }

        Ensure(newRev != lockedRev, "the replacement document was given the lockout's RevisionId");
        var same = Revision(await WhileHeld(() => PutPolicy(replacement), HoldBudgetSeconds));
        Ensure(same == newRev, "putting the identical replacement again changed its RevisionId");

        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(HoldBudgetSeconds);
        GetResourcePolicyResponse served;
        while (true)
        {
            try
            {
                served = await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn });
                if (served.RevisionId == newRev)
                {
                    break;
                }
            }
            catch (PolicyNotFoundException)
            {
            }

            Ensure(FidelityTime.UtcNow < deadline, $"revision {Py.Repr(newRev)} was never served");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var statement = FirstStatement(served.Policy);
        Ensure(
            (string?)statement["Effect"] == "Allow" && statement["Action"] is JsonValue action && (string?)action == "dynamodb:GetItem",
            $"the accepted replacement policy is served as {Py.Repr(ResourcePolicyChecks.Repr(statement))}");
    }

    /// <summary>
    /// The refusal <paramref name="call"/> raises; an unexpected success raises instead. The per-table
    /// in-use hold is re-raised so that a caller waiting it out retries.
    /// </summary>
    private static async Task<AwsError> RefusedUnlessHeld<T>(Func<Task<T>> call)
        where T : class
    {
        var error = await Refusal(call, result => $"expected a refusal, but the call succeeded: {result}");
        return error.Code == "ResourceInUseException" ? throw error.Exception : error;
    }

    /// <summary>Run <paramref name="call"/>, waiting out the per-table ResourceInUseException hold a policy change sets.</summary>
    private static async Task<T> WhileHeld<T>(Func<Task<T>> call, double budgetSeconds)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        var pause = 2.0;
        while (true)
        {
            try
            {
                return await call();
            }
            catch (ResourceInUseException ex)
            {
                Ensure(FidelityTime.UtcNow <= deadline, $"the table stayed in use for {Py.Repr(budgetSeconds)}s: {ex.Message}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 20.0);
        }
    }

    private static async Task DropTableOnceFree(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await WhileHeld(() => ddb.DeleteTableAsync(name), HoldBudgetSeconds);
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    /// <summary>The RevisionId a PutResourcePolicy answer carries, checked against its modeled length 1-255.</summary>
    private static string Revision(PutResourcePolicyResponse answer)
    {
        var rev = answer.RevisionId;
        Ensure(
            rev is { Length: >= 1 and <= 255 },
            $"PutResourcePolicy returned RevisionId {Py.Repr(rev)}, not a string of 1-255 characters");
        return rev;
    }

    private static string Policy(string arn, string principal, string effect, params string[] actions) =>
        ResourcePolicyChecks.Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "OwnCaller",
                ["Effect"] = effect,
                ["Principal"] = new JsonObject { ["AWS"] = principal },
                ["Action"] = new JsonArray([.. actions.Select(a => (JsonNode?)JsonValue.Create(a))]),
                ["Resource"] = arn,
            }),
        });

    /// <summary><c>json.loads(policy)["Statement"][0]</c>.</summary>
    private static JsonObject FirstStatement(string policy) => ResourcePolicyChecks.Loads(policy)["Statement"]![0]!.AsObject();
}
