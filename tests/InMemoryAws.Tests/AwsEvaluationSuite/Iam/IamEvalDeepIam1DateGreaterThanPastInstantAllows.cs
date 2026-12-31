// Translated from behavioral/iam/check_iam_eval_deep_iam_1_date_greater_than_past_instant_allows.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-eval-deep-iam-1-date-greater-than-past-instant-allows</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamEvalDeepIam1DateGreaterThanPastInstantAllows
{
    private const string Check = "iam-eval-deep-iam-1-date-greater-than-past-instant-allows";

    private const string Policy = "sim2real-behav-time-after";
    private const string Past = "2020-01-01T00:00:00Z";
    private const string Future = "2099-01-01T00:00:00Z";
    private static readonly HashSet<string> Propagation = new() { "InvalidClientTokenId", "SignatureDoesNotMatch" };

    // The AccessDenied message ends in a per-call authorization id (also embedded in the console
    // URL), so the full string is never repeatable: the message varies per call in that one token,
    // and a full match pins every other character.
    private const string AuthzTail = "\\. Go to https://\\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: [A-Za-z0-9]+";

    /// <summary>
    /// A DateGreaterThan aws:CurrentTime grant on a past instant allows the call, while the same document's
    /// DateGreaterThan grant on a future instant fails with AccessDenied and the exact message for the same
    /// principal, so the date condition is evaluated rather than ignored.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-eval-deep-iam-1-date-greater-than-past-instant-allows")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var user = FidelityContext.UniqueName("sim2real-behav-after-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var userArn = $"arn:aws:iam::{account}:user/{user}";

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = Policy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Sid"] = "PastInstant",
                        ["Effect"] = "Allow",
                        ["Action"] = "iam:GetUser",
                        ["Resource"] = userArn,
                        ["Condition"] = new JsonObject { ["DateGreaterThan"] = new JsonObject { ["aws:CurrentTime"] = Past } },
                    },
                    new JsonObject
                    {
                        ["Sid"] = "FutureInstant",
                        ["Effect"] = "Allow",
                        ["Action"] = "iam:ListUserTags",
                        ["Resource"] = userArn,
                        ["Condition"] = new JsonObject { ["DateGreaterThan"] = new JsonObject { ["aws:CurrentTime"] = Future } },
                    },
                    new JsonObject { ["Sid"] = "Barrier", ["Effect"] = "Allow", ["Action"] = "iam:ListAccessKeys", ["Resource"] = userArn }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = Policy }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }));
        var me = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        // Barrier on the unconditioned statement of the SAME document, three times running.
        var streak = new Dictionary<string, int> { ["n"] = 0 };

        async Task<int> Warm()
        {
            streak["n"] = await Outcome(() => me.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })) == ("OK", null) ? streak["n"] + 1 : 0;
            return streak["n"];
        }

        await Poll(Warm, n => n >= 3, timeoutS: 120, intervalS: 2, description: "the minted user's policy document becomes effective");

        foreach (var i in Enumerable.Range(0, 3))
        {
            var got = await Outcome(() => me.GetUserAsync(new GetUserRequest { UserName = user }));
            Ensure(
                got == ("OK", null),
                $"call {i + 1}/3: DateGreaterThan {Past} is already true, so iam:GetUser must be allowed; got {Py.Repr(got)}");
        }

        var seen = (await me.GetUserAsync(new GetUserRequest { UserName = user })).User;
        Ensure(seen.UserName == user && seen.Arn == userArn, $"the allowed GetUser must describe the minted user itself; got {Py.Repr(seen)}");

        var (code, message) = await Outcome(() => me.ListUserTagsAsync(new ListUserTagsRequest { UserName = user }));
        Ensure(
            code == "AccessDenied",
            $"DateGreaterThan {Future} is not yet true, so iam:ListUserTags must be AccessDenied; got {Py.Repr((code, message))}");
        var expected = $"User: {userArn} is not authorized to perform: iam:ListUserTags on resource: user {user} because no identity-based policy allows the iam:ListUserTags action";
        Ensure(
            message == ExpectedDenial(message!, expected),
            $"the future-instant denial must read as no applicable allow, exactly {Py.Repr(expected)} plus the authorization-details pointer; got {Py.Repr(message)}");
    }

    /// <summary>
    /// ("OK", None) on success, else (error code, error message). Only credential-propagation codes are
    /// retried (bounded): a fresh key flickers InvalidClientTokenId across IAM replicas. Every other code
    /// is returned on first sight.
    /// </summary>
    private static async Task<(string, string?)> Outcome(Func<Task> fn, int settleS = 60)
    {
        var deadline = FidelityTime.Monotonic() + settleS;

        while (true)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;

                if (Propagation.Contains(err.ErrorCode) && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                    continue;
                }

                return (err.ErrorCode, err.Message);
            }

            return ("OK", null);
        }
    }

    private static async Task<T> Poll<T, T2>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, T2 description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{Py.Str(description)} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// `head` followed by the authorization-details pointer that ends `message`: the pointer's region and
    /// per-request authorization id are the only parts read back from it.
    /// </summary>
    private static string ExpectedDenial(string message, string head)
    {
        var found = Py.Search(AuthzTail + @"\Z", message ?? "");
        return head + (found.Success ? found.Value : ". Go to <authorization-details pointer>");
    }
}
