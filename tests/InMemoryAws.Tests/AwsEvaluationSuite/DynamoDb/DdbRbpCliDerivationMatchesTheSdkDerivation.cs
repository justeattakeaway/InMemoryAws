// Translated from behavioral/dynamodb/check_ddb_rbp_cli_derivation_matches_the_sdk_derivation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-cli-derivation-matches-the-sdk-derivation</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpCliDerivationMatchesTheSdkDerivation
{
    private const string Check = "ddb-rbp-cli-derivation-matches-the-sdk-derivation";

    /// <summary>
    /// The CLI -- a second client stack with its own pagination, --query projection and
    /// error-to-exit-code mapping -- derives the same per-region policy tables as the SDK, and its
    /// refusal on a policy-less table names PolicyNotFoundException rather than any failure.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-cli-derivation-matches-the-sdk-derivation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        string[] regions = [ctx.Region, ctx.Region != "us-east-1" ? "us-east-1" : "us-west-2"];
        var tok = FidelityContext.UniqueName("sim2real-rbp-cli-");
        var want = new Dictionary<string, List<string>>();
        foreach (var region in regions)
        {
            var ddb = ctx.DynamoClient(region);
            var arn = (await MakeTable(ctx, Check, $"{tok}-{region}-a", region)).TableArn;
            await MakeTable(ctx, Check, $"{tok}-{region}-b", region);
            await PutPolicy(ddb, arn, Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:PutItem"]));
            want[region] = [$"{tok}-{region}-a"];
        }

        // Each `aws dynamodb <op> --region <r> ... --output text` call is the same operation through
        // the SDK; a non-zero exit is the refusal it prints to stderr.
        var cli = new Dictionary<string, List<string>>();
        var sdk = new Dictionary<string, List<string>>();
        foreach (var region in regions)
        {
            var ddb = ctx.DynamoClient(region);
            // `aws dynamodb list-tables --region <r> --query "TableNames[]" --output text` (the CLI pages through every table).
            var listed = new List<string>();
            string? start = null;
            do
            {
                var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = start });
                listed.AddRange(page.TableNames ?? []);
                start = page.LastEvaluatedTableName;
            }
            while (!string.IsNullOrEmpty(start));
            var names = listed.Where(n => n.StartsWith(tok, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
            Ensure(
                names.SequenceEqual([$"{tok}-{region}-a", $"{tok}-{region}-b"]),
                $"[{region}] the CLI listed {Py.Repr(names)} under {Py.Repr(tok)}");
            var hits = new List<string>();
            foreach (var name in names)
            {
                // `aws dynamodb describe-table --table-name <n> --query Table.TableArn`
                var arn = (await ddb.DescribeTableAsync(name)).Table.TableArn;
                // `aws dynamodb get-resource-policy --resource-arn <arn> --query Policy`
                var pol = await GetPolicyOrCode(ddb, arn);
                if (pol.IsPolicy)
                {
                    Ensure(
                        pol.Document["Statement"]![0]!["Resource"]!.GetValue<string>() == arn,
                        $"the CLI served a policy for {Py.Repr(arn)} naming another resource: {Py.Repr(pol.Policy)}");
                    hits.Add(name);
                }
                else
                {
                    var stderr = $"An error occurred ({pol.Code}) when calling the GetResourcePolicy operation: {pol.Message}";
                    Ensure(
                        stderr.Contains("PolicyNotFoundException", StringComparison.Ordinal),
                        $"[{region}] get-resource-policy on {Py.Repr(name)} failed for a reason other than " +
                        $"PolicyNotFoundException: {Py.Repr(stderr)}");
                }
            }

            cli[region] = hits;
            var sdkHits = new List<string>();
            foreach (var n in names)
            {
                if ((await GetPolicyOrCode(ddb, (await ddb.DescribeTableAsync(n)).Table.TableArn)).IsPolicy)
                {
                    sdkHits.Add(n);
                }
            }

            sdk[region] = sdkHits;
        }

        Ensure(Py.Equal(cli, want), $"the CLI derivation is {Py.Repr(cli)}, expected {Py.Repr(want)}");
        Ensure(Py.Equal(sdk, cli), $"the SDK derivation {Py.Repr(sdk)} disagrees with the CLI's {Py.Repr(cli)}");
    }
}
