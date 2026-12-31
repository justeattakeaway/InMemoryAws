// Translated from behavioral/sts/check_assume_role_session_name_empty_vs_absent_distinction.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-name-empty-vs-absent-distinction</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionNameEmptyVsAbsentDistinction
{
    /// <summary>
    /// AssumeRole rejects a RoleSessionName absent from the wire and one sent empty with ValidationError
    /// and distinct exact messages: "Member must not be null" versus the minimum-length violation. The
    /// absent case is a hand-signed request, as the SDK refuses to omit a required member.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-name-empty-vs-absent-distinction")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleName = FidelityContext.UniqueName("sim2real-behav-sessname-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        // Positive control: with a valid, present session name the same call succeeds once
        // trust has propagated -- proves the role/permissions are fine and isolates the
        // cases below to RoleSessionName wire-representation handling specifically.
        await WaitForAssumeRole(sts, new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "control-session" });

        var (codeAbsent, messageAbsent) = await RawAssumeRoleError(ctx, new Dictionary<string, string> { ["RoleArn"] = roleArn });
        Ensure(codeAbsent == "ValidationError", Py.Repr((codeAbsent, messageAbsent)));

        var (codeEmpty, messageEmpty) = await RawAssumeRoleError(ctx, new Dictionary<string, string> { ["RoleArn"] = roleArn, ["RoleSessionName"] = "" });
        Ensure(codeEmpty == "ValidationError", Py.Repr((codeEmpty, messageEmpty)));

        // Both land on the same top-level error CODE (ValidationError is the shared query-
        // protocol validation-failure code for AssumeRole), but the wire-absent case and the
        // wire-present-but-empty case must produce DISTINCT messages -- one about a missing/
        // null required member, the other about violating RoleSessionName's minimum-length
        // constraint. An emulator that can't even tell these two malformed requests apart
        // (identical message, or the wrong one) is not modeling the distinction faithfully.
        Ensure(
            messageAbsent == "1 validation error detected: Value null at 'roleSessionName' failed to satisfy constraint: Member must not be null",
            messageAbsent);
        Ensure(
            messageEmpty == "1 validation error detected: Value '' at 'roleSessionName' failed to satisfy constraint: Member must have length greater than or equal to 2",
            messageEmpty);
    }

    /// <summary>
    /// POST a hand-signed AssumeRole query-protocol request, bypassing botocore's client-side
    /// required-parameter enforcement, and pull the &lt;Code&gt;/&lt;Message&gt; out of the raw error XML.
    /// Uses the SAME endpoint/credentials the check's boto3 client is already wired to, so it works
    /// unmodified against real AWS or an emulator target.
    /// </summary>
    private static async Task<(string Code, string Message)> RawAssumeRoleError(FidelityContext ctx, Dictionary<string, string> extraParams)
    {
        var form = new Dictionary<string, string>(extraParams) { ["Action"] = "AssumeRole", ["Version"] = "2011-06-15" };
        var (status, text) = await PostForm(
            ctx,
            AwsServiceType.Sts,
            string.Join("&", form.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}")));
        var codeMatch = Py.Search(@"<Code>([^<]+)</Code>", text);
        var messageMatch = Py.Search(@"<Message>([^<]*)</Message>", text);
        var code = codeMatch.Success ? codeMatch.Groups[1].Value : $"HTTP{status}";
        var message = messageMatch.Success ? messageMatch.Groups[1].Value : Py.Head(text, 300);
        return (code, message);
    }

    private static async Task<Credentials> WaitForAssumeRole(AmazonSecurityTokenServiceClient stsClient, AssumeRoleRequest kwargs, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await stsClient.AssumeRoleAsync(kwargs)).Credentials;
            }
            catch (AmazonServiceException err)
            {
                if (err.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"assume_role never became permitted within {timeoutS}s: {lastErr?.Message}");
    }
}
