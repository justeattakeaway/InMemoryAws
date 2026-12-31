// Translated from behavioral/dynamodb__iam__sts/check_search_vectors_table_read_role_denied_index_arn_grant_allowed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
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

/// <summary>dynamodb__iam__sts.search-vectors-table-read-role-denied-index-arn-grant-allowed</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsTableReadRoleDeniedIndexArnGrantAllowed
{
    private const string Check = "search-vectors-table-read-role-denied-index-arn-grant-allowed";

    /// <summary>
    /// SearchVectors needs dynamodb:SearchVectors granted on the vector index's own ARN: a role holding
    /// only GetItem/Query/Scan on the table is denied, and the same role succeeds once that action is
    /// granted on the index ARN. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/vector-search.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.search-vectors-table-read-role-denied-index-arn-grant-allowed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName("sim2real-vecgsi-");
        var indexName = "vec-idx";
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
            VectorIndexes = 
            [
                new VectorIndex
                {
                    IndexName = indexName,
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "embedding" },
                    Dimensions = 3,
                    DistanceFunction = "COSINE",
                    Projection = new Projection { ProjectionType = "ALL" },
                },
            ],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table }), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 250);

        var described = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table;
        var vectorIndexes = (described.VectorIndexes ?? []);
        Ensure(vectorIndexes.Count > 0, "CreateTable accepted VectorIndexes but DescribeTable reports none");
        var deadline = FidelityTime.Monotonic() + 120;

        while (vectorIndexes[0].IndexStatus?.Value != "ACTIVE" && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            vectorIndexes = ((await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.VectorIndexes ?? []);
            Ensure(vectorIndexes.Count > 0, "the vector index disappeared while it was backfilling");
        }

        Ensure(
            vectorIndexes[0].IndexStatus?.Value == "ACTIVE",
            $"the vector index never became ACTIVE: {Py.Repr(vectorIndexes[0].IndexStatus?.Value)}");
        var tableArn = described.TableArn;
        var indexArn = vectorIndexes[0].IndexArn;

        List<AttributeValue> vector = [N("0.1"), N("0.2"), N("0.3")];
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue> { ["pk"] = S("item-1"), ["embedding"] = new AttributeValue { L = vector } },
        });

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
        JsonNode? readOnlyStatement = new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:Query", "dynamodb:Scan"),
            ["Resource"] = tableArn,
        };

        async Task<(string, string)> MakeRole(string namePrefix, JsonNode? statements)
        {
            var name = FidelityContext.UniqueName(namePrefix);
            var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = name,
                AssumeRolePolicyDocument = Dumps(trust),
                Path = "/",
                Tags = [new IamTag { Key = "sim2real", Value = Check }],
            })).Role.Arn;
            ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
            await iam.PutRolePolicyAsync(new PutRolePolicyRequest
            {
                RoleName = name,
                PolicyName = "policy",
                PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements?.DeepClone() }),
            });
            ctx.OnCleanup(Teardown(
                () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "policy" }),
                "NoSuchEntity"));
            return (name, arn);
        }

        var (deniedRole, deniedRoleArn) = await MakeRole("sim2real-vecgsi-denied-", new JsonArray((JsonNode?)readOnlyStatement?.DeepClone()));
        var (allowedRole, allowedRoleArn) = await MakeRole(
            "sim2real-vecgsi-allowed-",
            new JsonArray(
                readOnlyStatement?.DeepClone(),
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "dynamodb:SearchVectors", ["Resource"] = indexArn }));

        var sts = ctx.Sts;

        async Task<(AmazonDynamoDBClient, string)> Assume(string roleArn)
        {
            var notYet = new HashSet<(string, string)>
            {
                ("AccessDenied", $"User: {caller.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}"),
            };
            var assumed = await RetryDenied(
                () => sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = Py.Head(FidelityContext.UniqueName("sim2real-vecgsi-"), 64),
                    DurationSeconds = 3600,
                }),
                notYet,
                timeoutS: 90.0,
                description: $"sts:AssumeRole on {roleArn}");
            var creds = assumed.Credentials;
            var principal = assumed.AssumedRoleUser.Arn;
            var client = ctx.DynamoClient(credentials: creds);
            return (client, principal);
        }

        var tokenNotYet = ("InvalidClientTokenId", "The security token included in the request is invalid.");

        var (sDenied, deniedPrincipal) = await Assume(deniedRoleArn);

        var deniedGetItem = ("AccessDeniedException", $"User: {deniedPrincipal} is not authorized to perform: dynamodb:GetItem on resource: {tableArn} because no identity-based policy allows the dynamodb:GetItem action");
        // Positive control: the table-read-only role can read the table it was scoped to -- the
        // denial below is specific to SearchVectors, not a propagation failure or a broken role.
        var got = await RetryDenied(
            () => sDenied.GetItemAsync(new GetItemRequest
            {
                TableName = table,
                Key = new Dictionary<string, AttributeValue> { ["pk"] = S("item-1") },
                ConsistentRead = true,
            }),
            new HashSet<(string, string)> { tokenNotYet, deniedGetItem },
            timeoutS: 90.0,
            description: "GetItem under the table-read-only role");
        Ensure(
            Py.Equal(
                (got.Item ?? []),
                new Dictionary<string, AttributeValue> { ["pk"] = S("item-1"), ["embedding"] = new AttributeValue { L = vector } }),
            $"GetItem under the read-only role returned an unexpected item: {Py.Repr((got.Item ?? []))}");

        var deniedSearchVectors = ("AccessDeniedException", $"User: {deniedPrincipal} is not authorized to perform: dynamodb:SearchVectors on resource: {indexArn} because no identity-based policy allows the dynamodb:SearchVectors action");
        await ExpectError(
            () => sDenied.SearchVectorsAsync(new SearchVectorsRequest { TableName = table, IndexName = indexName, SearchVector = vector, TopK = 1 }),
            deniedSearchVectors.Item1, deniedSearchVectors.Item2);

        // A role granted dynamodb:SearchVectors scoped to the index's own ARN succeeds, proving the
        // denial above is the dedicated-grant rule and not a broken role or vector index.
        var (sAllowed, allowedPrincipal) = await Assume(allowedRoleArn);
        var deniedSearchVectorsAllowedRole = ("AccessDeniedException", $"User: {allowedPrincipal} is not authorized to perform: dynamodb:SearchVectors on resource: {indexArn} because no identity-based policy allows the dynamodb:SearchVectors action");
        var results = await RetryDenied(
            async () => ((await sAllowed.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = table,
                IndexName = indexName,
                SearchVector = vector,
                TopK = 1,
            })).SearchResults ?? []),
            new HashSet<(string, string)> { tokenNotYet, deniedSearchVectorsAllowedRole },
            timeoutS: 90.0,
            description: "SearchVectors under the role granted dynamodb:SearchVectors on the index ARN");
        Ensure(results.Count == 1, $"expected exactly 1 search result, got {Py.Repr(results)}");
        Ensure(
            Py.Equal((results[0].Item ?? []), new Dictionary<string, AttributeValue> { ["pk"] = S("item-1") }),
            $"SearchVectors returned an unexpected item: {Py.Repr((results[0].Item ?? []))}");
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
