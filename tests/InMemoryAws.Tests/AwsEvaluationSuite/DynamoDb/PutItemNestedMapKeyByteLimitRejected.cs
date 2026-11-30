// Translated from behavioral/dynamodb/check_put_item_nested_map_key_byte_limit_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-nested-map-key-byte-limit-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemNestedMapKeyByteLimitRejected
{
    private const string Check = "put-item-nested-map-key-byte-limit-rejected";
    private const int MaxBytes = 65535;
    private const string TooLarge = "1 validation error detected: Attribute name is too large, must be less than 65536 bytes";
    private const string Empty = "1 validation error detected: Empty attribute name";

    /// <summary>
    /// A key inside an M attribute may be up to 65535 bytes: that key is stored and read back,
    /// while one byte more (ASCII or two-byte UTF-8) or an empty key is refused and nothing is written.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-nested-map-key-byte-limit-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-mapkey-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var widest = new string('m', MaxBytes);
        await ddb.PutItemAsync(table, Item(("pk", S("fits")), ("doc", M((widest, N("7")), ("short", S("kept"))))));
        var stored = await ddb.ConsistentItem(table, Item(("pk", S("fits"))));
        var doc = stored?.GetValueOrDefault("doc")?.M ?? [];
        var lengths = doc.Keys.Select(k => k.Length).Order().ToList();
        Ensure(
            lengths.SequenceEqual([5, MaxBytes]),
            $"the stored map should hold a 5- and a {MaxBytes}-byte key; key lengths {Py.Repr(lengths)}");
        Ensure(Py.Equal(doc.GetValueOrDefault(widest), N("7")), $"the value under the widest key read back as {Py.Repr(doc.GetValueOrDefault(widest))}");

        var oversized = new (string Label, string Key)[]
        {
            ("ascii", new string('m', MaxBytes + 1)),
            // 32768 two-byte characters: fewer characters than the limit, one byte over it.
            ("utf8", new string('é', (MaxBytes + 1) / 2)),
        };
        foreach (var (label, key) in oversized)
        {
            var got = (await Refusal(
                () => ddb.PutItemAsync(table, Item(("pk", S(label)), ("doc", M((key, S("x")))))),
                answer => $"the write was expected to be refused but succeeded: {answer}")).CodeAndMessage();
            Ensure(
                got == ("ValidationException", TooLarge),
                $"a {Encoding.UTF8.GetByteCount(key)}-byte {label} map key should be refused as too large; got {Py.Repr(got)}");
            var absent = await ddb.ConsistentItem(table, Item(("pk", S(label))));
            Ensure(absent is null, $"the refused {label} item was stored anyway: {Py.Repr(absent)}");
        }

        var empty = (await Refusal(
            () => ddb.PutItemAsync(table, Item(("pk", S("blank")), ("doc", M(("", S("x")))))),
            answer => $"the write was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(empty == ("ValidationException", Empty), $"an empty map key should be refused; got {Py.Repr(empty)}");
        var blank = await ddb.ConsistentItem(table, Item(("pk", S("blank"))));
        Ensure(blank is null, $"the item with an empty map key was stored anyway: {Py.Repr(blank)}");
    }
}
