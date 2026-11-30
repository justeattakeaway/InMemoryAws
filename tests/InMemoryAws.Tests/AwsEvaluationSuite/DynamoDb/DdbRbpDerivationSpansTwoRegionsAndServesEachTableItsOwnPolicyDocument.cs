// Translated from behavioral/dynamodb/check_ddb_rbp_derivation_spans_two_regions_and_serves_each_table_its_own_policy_document.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-derivation-spans-two-regions-and-serves-each-table-its-own-policy-document</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpDerivationSpansTwoRegionsAndServesEachTableItsOwnPolicyDocument
{
    private const string Check = "ddb-rbp-derivation-spans-two-regions-and-serves-each-table-its-own-policy-document";

    /// <summary>
    /// Deriving which tables carry a resource-based policy keeps every qualifying table in a
    /// region, each served with its own document, not just the first one found.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-derivation-spans-two-regions-and-serves-each-table-its-own-policy-document")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        string[] regions = [ctx.Region, ctx.Region != "us-east-1" ? "us-east-1" : "us-west-2"];
        var tok = FidelityContext.UniqueName("sim2real-rbp-drv-");
        var want = new Dictionary<string, List<string>>();
        var plain = new Dictionary<string, List<string>>();
        var docs = new Dictionary<string, string>();

        foreach (var region in regions)
        {
            var ddb = ctx.DynamoClient(region);
            var withA = $"{tok}-{region}-a";
            var withB = $"{tok}-{region}-b";
            var without = $"{tok}-{region}-c";
            var arnA = (await MakeTable(ctx, Check, withA, region)).TableArn;
            var arnB = (await MakeTable(ctx, Check, withB, region)).TableArn;
            await MakeTable(ctx, Check, without, region);
            var docA = Dumps(Doc(ctx, arnA, ["dynamodb:GetItem", "dynamodb:PutItem"]));
            var docB = Dumps(Doc(ctx, arnB, ["dynamodb:Query", "dynamodb:Scan", "dynamodb:DescribeTable"]));
            await PutPolicy(ddb, arnA, docA);
            await PutPolicy(ddb, arnB, docB);
            want[region] = [.. new[] { withA, withB }.Order(StringComparer.Ordinal)];
            plain[region] = [without];
            docs[$"{region}/{withA}"] = docA;
            docs[$"{region}/{withB}"] = docB;
        }

        // The derivation a client runs: list -> describe -> get-resource-policy, scoped to this run's
        // token so a sibling lease's tables cannot change the answer.
        var derived = new Dictionary<string, List<string>>();
        var served = new Dictionary<string, string>();
        foreach (var region in regions)
        {
            var ddb = ctx.DynamoClient(region);
            var names = await ListTables(ddb, tok);
            List<string> expectedNames = [.. want[region].Concat(plain[region]).Order(StringComparer.Ordinal)];
            Ensure(
                names.Order(StringComparer.Ordinal).SequenceEqual(expectedNames),
                $"[{region}] ListTables under {Py.Repr(tok)} returned {Py.Repr(names.Order(StringComparer.Ordinal).ToList())}, expected the three " +
                $"tables this check created there: {Py.Repr(expectedNames)}");
            var hits = new List<string>();
            foreach (var name in names)
            {
                var arn = (await ddb.DescribeTableAsync(name)).Table.TableArn;
                Ensure(
                    arn.Contains($":{region}:", StringComparison.Ordinal) && arn.EndsWith($":table/{name}", StringComparison.Ordinal),
                    $"[{region}] DescribeTable({Py.Repr(name)}) reported TableArn {Py.Repr(arn)}, which does not " +
                    "name the region it was asked in");
                var got = await GetPolicyOrCode(ddb, arn);
                var key = $"{region}/{name}";
                if (got.IsPolicy)
                {
                    hits.Add(name);
                    served[key] = got.Policy!;
                }
                else
                {
                    var wantErr = ("PolicyNotFoundException", $"Resource-based policy not found for the provided ResourceArn: {arn}");
                    Ensure(
                        got.Error == wantErr,
                        $"[{region}] GetResourcePolicy on the policy-less table {Py.Repr(name)} answered " +
                        $"{got.ReprWithMessage()}, expected {ErrorRepr(wantErr)}");
                }
            }

            derived[region] = [.. hits.Order(StringComparer.Ordinal)];
        }

        Ensure(
            Py.Equal(derived, want),
            $"the tables derived as carrying a resource-based policy are {Py.Repr(derived)}, expected " +
            $"exactly {Py.Repr(want)} -- every policy-bearing table in a region, never the policy-less one");
        foreach (var (key, doc) in docs)
        {
            Ensure(
                SameMeaning(Loads(served[key]), Loads(doc)),
                $"{key} derived with policy document {Py.Repr(served[key])}, expected its own " +
                $"{Py.Repr(doc)} -- not a sibling table's");
        }
    }

    /// <summary><c>_list_tables</c>: every table name under the prefix, paginated: the account is shared, so page one is not the answer.</summary>
    private static async Task<List<string>> ListTables(IAmazonDynamoDB ddb, string prefix)
    {
        var names = new List<string>();
        string? start = null;
        do
        {
            var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = start });
            names.AddRange((page.TableNames ?? []).Where(n => n.StartsWith(prefix, StringComparison.Ordinal)));
            start = page.LastEvaluatedTableName;
        }
        while (!string.IsNullOrEmpty(start));
        return names;
    }
}
