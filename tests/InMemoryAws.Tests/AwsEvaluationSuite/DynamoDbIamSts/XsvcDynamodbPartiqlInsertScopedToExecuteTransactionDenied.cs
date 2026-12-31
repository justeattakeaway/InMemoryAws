// Translated from behavioral/dynamodb__iam__sts/check_xsvc_dynamodb_partiql_insert_scoped_to_execute_transaction_denied.py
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

/// <summary>dynamodb__iam__sts.xsvc-dynamodb-partiql-insert-scoped-to-execute-transaction-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcDynamodbPartiqlInsertScopedToExecuteTransactionDenied
{
    private const string Check = "xsvc-dynamodb-partiql-insert-scoped-to-execute-transaction-denied";

    private static readonly (string, string) TokenNotYet = ("InvalidClientTokenId", "The security token included in the request is invalid.");

    /// <summary>
    /// An IAM policy granting dynamodb:PartiQLInsert only when
    /// dynamodb:EnclosingOperation=ExecuteTransaction denies a bare ExecuteStatement INSERT and writes
    /// nothing, while the identical INSERT inside ExecuteTransaction succeeds. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-iam.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.xsvc-dynamodb-partiql-insert-scoped-to-execute-transaction-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName("sim2real-xsvc-ddbql-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table }), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 1, maxAttempts: 60);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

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
        var policyName = "partiql-insert-select-txn-only";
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
                    ["Action"] = new JsonArray("dynamodb:PartiQLInsert", "dynamodb:PartiQLSelect"),
                    ["Resource"] = tableArn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["dynamodb:EnclosingOperation"] = "ExecuteTransaction" } },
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

        var bareDenied = ("AccessDeniedException", $"User: {principal} is not authorized to perform: dynamodb:PartiQLInsert on resource: {tableArn} because no identity-based policy allows the dynamodb:PartiQLInsert action");

        // The identical INSERT, enclosed in ExecuteTransaction, matches the condition and succeeds --
        // bounded-retried against IAM propagation, the same way the role's trust was.
        await RetryDenied(
            () => s.ExecuteTransactionAsync(new ExecuteTransactionRequest
            {
                TransactStatements = 
                [
                    new ParameterizedStatement { Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?}}", Parameters = [S("txn")] },
                ],
            }),
            new HashSet<(string, string)> { TokenNotYet, bareDenied },
            timeoutS: 90.0,
            description: "ExecuteTransaction INSERT under the ExecuteTransaction-only policy");

        // A bare ExecuteStatement INSERT has no enclosing ExecuteTransaction, so the condition never
        // matches and the identity policy grants nothing else: the call is denied unconditionally.
        await ExpectError(
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?}}",
                Parameters = [S("bare")],
            }),
            bareDenied.Item1, bareDenied.Item2);
        Ensure(
            (await ddb.GetItemAsync(new GetItemRequest
            {
                TableName = table,
                Key = new Dictionary<string, AttributeValue> { ["pk"] = S("bare") },
                ConsistentRead = true,
            })).Item is null,
            "a denied bare ExecuteStatement INSERT wrote an item");
        var written = ((await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = new Dictionary<string, AttributeValue> { ["pk"] = S("txn") },
            ConsistentRead = true,
        })).Item ?? []);
        Ensure(
            Py.Equal(written, new Dictionary<string, AttributeValue> { ["pk"] = S("txn") }),
            $"ExecuteTransaction INSERT did not land: {Py.Repr(written)}");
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
