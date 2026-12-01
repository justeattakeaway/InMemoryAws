// Translated from behavioral/dynamodb/check_ddb_rbp_omitted_policy_version_defaults_to_2008_10_17.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-omitted-policy-version-defaults-to-2008-10-17</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpOmittedPolicyVersionDefaultsTo20081017
{
    private const string Check = "ddb-rbp-omitted-policy-version-defaults-to-2008-10-17";

    /// <summary>
    /// A policy put with no Version element is stored with Version 2008-10-17, the IAM default.
    /// The default matters because policy variables only evaluate under 2012-10-17, so a silently
    /// substituted version changes what the policy means, not just its text.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-omitted-policy-version-defaults-to-2008-10-17")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tok = FidelityContext.UniqueName("sim2real-rbp-ver-");
        var bare = (await MakeTable(ctx, Check, $"{tok}-bare")).TableArn;
        var declared = (await MakeTable(ctx, Check, $"{tok}-declared")).TableArn;

        await PutPolicy(ddb, bare, Doc(ctx, bare, ["dynamodb:GetItem"], version: null));
        await PutPolicy(ddb, declared, Doc(ctx, declared, ["dynamodb:GetItem"]));

        var storedBare = (await GetPolicyOrCode(ddb, bare)).Document.AsObject();
        var storedDeclared = (await GetPolicyOrCode(ddb, declared)).Document.AsObject();
        Ensure(
            storedDeclared["Version"]?.GetValue<string>() == "2012-10-17",
            $"control: a declared Version must survive, got {Py.Repr(Repr(storedDeclared))}");
        Ensure(
            storedBare["Version"]?.GetValue<string>() == "2008-10-17",
            $"a policy put without Version is stored as {Py.Repr(Repr(storedBare))}; real AWS fills in the IAM " +
            "default Version 2008-10-17");
        var withoutVersion = new JsonObject(storedBare.Where(p => p.Key != "Version").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        Ensure(
            SameMeaning(withoutVersion, Doc(ctx, bare, ["dynamodb:GetItem"], version: null)),
            $"apart from the defaulted Version the stored policy {Py.Repr(Repr(storedBare))} must be unchanged");
    }
}
