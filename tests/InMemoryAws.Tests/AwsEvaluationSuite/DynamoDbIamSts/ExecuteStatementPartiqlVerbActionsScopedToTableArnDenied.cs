// Translated from behavioral/dynamodb__iam__sts/check_execute_statement_partiql_verb_actions_scoped_to_table_arn_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.execute-statement-partiql-verb-actions-scoped-to-table-arn-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementPartiqlVerbActionsScopedToTableArnDenied
{
    private const string Check = "execute-statement-partiql-verb-actions-scoped-to-table-arn-denied";

    private static readonly (string, string) TokenNotYet = ("InvalidClientTokenId", "The security token included in the request is invalid.");
    private static readonly (string, string) SessionNotYet = ("UnrecognizedClientException", "The security token included in the request is invalid.");

    /// <summary>
    /// A policy granting PartiQLSelect and PartiQLInsert on one table's ARN allows ExecuteStatement SELECT
    /// and INSERT there, denies PartiQLUpdate and PartiQLDelete on the same table, and denies PartiQLSelect
    /// on a second table the grant never named. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-iam.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.execute-statement-partiql-verb-actions-scoped-to-table-arn-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var tableA = FidelityContext.UniqueName("sim2real-xsvc-ddbql-a-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = tableA,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = tableA }), "ResourceNotFoundException"));

        var tableB = FidelityContext.UniqueName("sim2real-xsvc-ddbql-b-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = tableB,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = tableB }), "ResourceNotFoundException"));

        await ddb.WaitForTableExists(tableA, delaySeconds: 1, maxAttempts: 60);
        await ddb.WaitForTableExists(tableB, delaySeconds: 1, maxAttempts: 60);
        var tableAArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = tableA })).Table.TableArn;
        var tableBArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = tableB })).Table.TableArn;

        await ddb.PutItemAsync(new PutItemRequest { TableName = tableA, Item = new Dictionary<string, AttributeValue> { ["pk"] = S("seed") } });
        await ddb.PutItemAsync(new PutItemRequest { TableName = tableB, Item = new Dictionary<string, AttributeValue> { ["pk"] = S("seed") } });

        var role = FidelityContext.UniqueName("sim2real-xsvc-ddbql-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Path = "/",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        var policyName = "partiql-select-insert-table-a-only";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("dynamodb:PartiQLSelect", "dynamodb:PartiQLInsert"),
                    ["Resource"] = tableAArn,
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policyName }),
            "NoSuchEntity"));

        var sts = ctx.Sts;
        var assumeNotYet = new HashSet<(string, string)>
        {
            ("AccessDenied", $"User: {caller.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}"),
        };
        var assumed = await RetryDenied(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = Py.Head(FidelityContext.UniqueName("sim2real-ddbql-"), 64),
                DurationSeconds = 3600,
            }),
            assumeNotYet,
            timeoutS: 90.0,
            description: "sts:AssumeRole on the freshly created role");
        var creds = assumed.Credentials;
        var principal = assumed.AssumedRoleUser.Arn;
        var s = ctx.DynamoClient(credentials: creds);

        (string, string) Denied(string action, string resourceArn)
        {
            return ("AccessDeniedException", $"User: {principal} is not authorized to perform: {action} on resource: {resourceArn} because no identity-based policy allows the {action} action");
        }

        var selectADenied = Denied("dynamodb:PartiQLSelect", tableAArn);
        var insertADenied = Denied("dynamodb:PartiQLInsert", tableAArn);
        var updateADenied = Denied("dynamodb:PartiQLUpdate", tableAArn);
        var deleteADenied = Denied("dynamodb:PartiQLDelete", tableAArn);
        var selectBDenied = Denied("dynamodb:PartiQLSelect", tableBArn);

        // The granted verb on the granted table: retried once against the exact denial IAM and
        // session-token propagation answer before the credentials and inline policy take effect.
        var selectResult = await RetryDenied(
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{tableA}\" WHERE pk = ?",
                Parameters = [S("seed")],
            }),
            new HashSet<(string, string)> { TokenNotYet, SessionNotYet, selectADenied },
            timeoutS: 90.0,
            description: "SELECT on table A under the table-A-scoped policy");
        Ensure(
            Py.Equal(
                (selectResult.Items ?? []),
                new List<Dictionary<string, AttributeValue>> { new Dictionary<string, AttributeValue> { ["pk"] = S("seed") } }),
            $"unexpected SELECT result: {Py.Repr((selectResult.Items ?? []))}");

        await RetryDenied(
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"INSERT INTO \"{tableA}\" VALUE {{'pk': ?}}",
                Parameters = [S("inserted")],
            }),
            new HashSet<(string, string)> { TokenNotYet, SessionNotYet, insertADenied },
            timeoutS: 90.0,
            description: "INSERT on table A under the table-A-scoped policy");
        var written = ((await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = tableA,
            Key = new Dictionary<string, AttributeValue> { ["pk"] = S("inserted") },
            ConsistentRead = true,
        })).Item ?? []);
        Ensure(
            Py.Equal(written, new Dictionary<string, AttributeValue> { ["pk"] = S("inserted") }),
            $"granted INSERT did not land: {Py.Repr(written)}");

        // The same table, verbs the policy never grants: denied regardless of propagation state.
        await ExpectError(
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"UPDATE \"{tableA}\" SET extra = ? WHERE pk = ?",
                Parameters = [S("x"), S("seed")],
            }),
            updateADenied.Item1, updateADenied.Item2);
        var unchanged = ((await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = tableA,
            Key = new Dictionary<string, AttributeValue> { ["pk"] = S("seed") },
            ConsistentRead = true,
        })).Item ?? []);
        Ensure(!unchanged.ContainsKey("extra"), $"a denied UPDATE wrote extra: {Py.Repr(unchanged)}");

        await ExpectError(
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"DELETE FROM \"{tableA}\" WHERE pk = ?",
                Parameters = [S("seed")],
            }),
            deleteADenied.Item1, deleteADenied.Item2);
        var stillThere = ((await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = tableA,
            Key = new Dictionary<string, AttributeValue> { ["pk"] = S("seed") },
            ConsistentRead = true,
        })).Item ?? []);
        Ensure(
            Py.Equal(stillThere, new Dictionary<string, AttributeValue> { ["pk"] = S("seed") }),
            $"a denied DELETE removed the item: {Py.Repr(stillThere)}");

        // A different table: the grant on table A's ARN confers nothing on table B.
        await ExpectError(
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{tableB}\" WHERE pk = ?",
                Parameters = [S("seed")],
            }),
            selectBDenied.Item1, selectBDenied.Item2);
    }

    /// <summary>
    /// (code, message) of the ClientError fn() raises; raises if the call unexpectedly succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"call was expected to be DENIED but succeeded: {Py.Repr(result)}");

    private static async Task ExpectError<T>(Func<Task<T>> fn, string code, string message)
    {
        var (gotCode, gotMessage) = await Error(fn);
        Ensure(gotCode == code, $"expected {Py.Repr(code)}, got {Py.Repr(gotCode)} ({Py.Repr(gotMessage)})");
        Ensure(gotMessage == message, $"unexpected message {Py.Repr(gotMessage)}");
    }

    /// <summary>
    /// Retry fn() only while it raises one of the exact `not_yet` (code, message) pairs that IAM
    /// role/policy propagation answers; the bounded retry at first use IS the wait.
    /// </summary>
    private static async Task<T> RetryDenied<T>(Func<Task<T>> fn, IReadOnlyCollection<(string, string)> notYet, double timeoutS = 90.0, double intervalS = 3.0, string description = "call")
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
                var err = exc;
                var pair = (err.ErrorCode, err.Message);

                if (!notYet.Contains(pair) || FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"{description} failed with {Py.Repr(err.ErrorCode)}: {Py.Repr(err.Message)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }
}
