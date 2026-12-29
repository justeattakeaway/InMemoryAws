// Translated from behavioral/dynamodb/check_update_item_false_condition_with_total_capacity_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-false-condition-with-total-capacity-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemFalseConditionWithTotalCapacityRejected
{
    private const string Check = "update-item-false-condition-with-total-capacity-rejected";

    /// <summary>
    /// An UpdateItem whose ConditionExpression is false fails with ConditionalCheckFailedException,
    /// carries no ConsumedCapacity although TOTAL was asked for, and leaves the item unchanged.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.ConditionExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-false-condition-with-total-capacity-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // botocore's after-call hook: each UpdateItem's HTTP status and JSON body as sent on the wire.
        var bodies = new List<(int Status, JsonElement Body)>();
        var ddb = TappedClient(ctx, bodies);
        var table = FidelityContext.UniqueName("sim2real-ddb-uiccf-");
        await ddb.CreateKeyedTable(table, "ticket", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        foreach (var key in new[] { "t-control", "t-guarded" })
        {
            await ddb.PutItemAsync(table, Item(("ticket", S(key)), ("status", S("open")), ("edits", N("0"))));
        }

        // The legal neighbour: the same update whose condition holds applies and is billed, and its
        // wire body shows the tap sees ConsumedCapacity when the service sends it.
        var mark = bodies.Count;
        var done = await Close(ddb, table, "t-control", "open");
        var (status, wire) = LastBody(bodies, mark);
        Ensure(
            status == 200 && wire.TryGetProperty("ConsumedCapacity", out var wireCc)
                && wireCc.TryGetProperty("CapacityUnits", out var wireUnits) && wireUnits.GetDouble() == 1.0,
            $"the satisfied update's wire body must carry 1.0 consumed units, got {status} {Py.Repr(wire)}");
        var cc = done.ConsumedCapacity;
        Ensure(
            cc is not null && cc.TableName == table && cc.CapacityUnits == 1.0,
            $"a satisfied conditional update must report 1.0 units on {Py.Repr(table)}, got {Py.Repr(DynamoDbItemKeyChecks.Shown(cc))}");
        var control = await Read(ddb, table, "t-control");
        Ensure(
            Py.Equal(control, Item(("ticket", S("t-control")), ("status", S("closed")), ("edits", N("1")))),
            $"the satisfied update must close the control ticket, it reads {Py.Repr(control)}");

        mark = bodies.Count;
        var refused = await RefusedWith(
            () => Close(ddb, table, "t-guarded", "pending"),
            answer => $"the conditional update was expected to be refused but returned {answer}");
        Ensure(refused == ConditionFailed, $"expected {Py.Repr(ConditionFailed)}, got {Py.Repr(refused)}");
        (status, wire) = LastBody(bodies, mark);
        var refusedCc = wire.TryGetProperty("ConsumedCapacity", out var reported) ? reported : (JsonElement?)null;
        Ensure(
            status == 400 && refusedCc is null,
            $"the refused update's wire body must carry no ConsumedCapacity, got {status} " +
            $"{Py.Repr(refusedCc)}");
        var guarded = await Read(ddb, table, "t-guarded");
        Ensure(
            Py.Equal(guarded, Item(("ticket", S("t-guarded")), ("status", S("open")), ("edits", N("0")))),
            $"the refused update must leave the guarded ticket unchanged, it reads {Py.Repr(guarded)}");

        // Restored condition: the identical request with the value the item holds now applies.
        var retried = await Close(ddb, table, "t-guarded", "open");
        Ensure(
            retried.ConsumedCapacity?.CapacityUnits == 1.0,
            $"the corrected update must report 1.0 units, got {Py.Repr(DynamoDbItemKeyChecks.Shown(retried.ConsumedCapacity))}");
        guarded = await Read(ddb, table, "t-guarded");
        Ensure(
            Py.Equal(guarded, Item(("ticket", S("t-guarded")), ("status", S("closed")), ("edits", N("1")))),
            $"the corrected update must close the guarded ticket, it reads {Py.Repr(guarded)}");
    }

    /// <summary>The one wire body appended since <paramref name="before"/>; anything else is a retry or a lost call.</summary>
    private static (int Status, JsonElement Body) LastBody(List<(int Status, JsonElement Body)> bodies, int before)
    {
        var fresh = bodies[before..];
        Ensure(fresh.Count == 1, $"expected exactly one UpdateItem on the wire, saw {fresh.Count}");
        return fresh[0];
    }

    /// <summary>Move the ticket's status from <paramref name="expect"/> to closed, asking for TOTAL capacity.</summary>
    private static Task<UpdateItemResponse> Close(IAmazonDynamoDB ddb, string table, string key, string expect) =>
        ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("ticket", S(key))),
            UpdateExpression = "SET #st = :new, edits = edits + :one",
            ConditionExpression = "#st = :want",
            ExpressionAttributeNames = Names(("#st", "status")),
            ExpressionAttributeValues = Item((":new", S("closed")), (":want", S(expect)), (":one", N("1"))),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.ConsistentItem(table, Item(("ticket", S(key))));

    private static AmazonDynamoDBClient TappedClient(FidelityContext ctx, List<(int Status, JsonElement Body)> bodies)
    {
        var tap = new BodyTap(ctx.RawHttpClient(AwsServiceType.DynamoDb), bodies);
        var client = new AmazonDynamoDBClient(new BasicAWSCredentials("test", "test"), new AmazonDynamoDBConfig
        {
            ServiceURL = $"https://dynamodb.{ctx.Region}.amazonaws.com",
            AuthenticationRegion = ctx.Region,
            RetryMode = RequestRetryMode.Standard,
            MaxErrorRetry = 2,
            IgnoreConfiguredEndpointUrls = true,
            HttpClientFactory = new TapFactory(tap),
        });
        ctx.OnCleanup(() =>
        {
            client.Dispose();
            tap.Dispose();
            return Task.CompletedTask;
        });
        return client;
    }

    /// <summary>Forwards each request to the cloud, keeping every UpdateItem answer before the SDK parses it.</summary>
    private sealed class BodyTap(HttpClient forward, List<(int Status, JsonElement Body)> bodies) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var copy = new HttpRequestMessage(request.Method, request.RequestUri);
            foreach (var (name, values) in request.Headers)
            {
                copy.Headers.TryAddWithoutValidation(name, values);
            }

            copy.Content = new ByteArrayContent(await request.Content!.ReadAsByteArrayAsync(cancellationToken));
            foreach (var (name, values) in request.Content.Headers)
            {
                copy.Content.Headers.TryAddWithoutValidation(name, values);
            }

            // HttpClient buffers the answer, so the SDK can read it again.
            var response = await forward.SendAsync(copy, cancellationToken);
            if (request.Headers.GetValues("X-Amz-Target").Single().EndsWith(".UpdateItem", StringComparison.Ordinal))
            {
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                bodies.Add(((int)response.StatusCode, body.RootElement.Clone()));
            }

            return response;
        }
    }

    private sealed class TapFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);

        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => false;
    }
}
