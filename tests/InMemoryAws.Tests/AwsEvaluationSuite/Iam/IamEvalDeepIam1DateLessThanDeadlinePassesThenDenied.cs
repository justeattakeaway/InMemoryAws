// Translated from behavioral/iam/check_iam_eval_deep_iam_1_date_less_than_deadline_passes_then_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-eval-deep-iam-1-date-less-than-deadline-passes-then-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamEvalDeepIam1DateLessThanDeadlinePassesThenDenied
{
    private const string Check = "iam-eval-deep-iam-1-date-less-than-deadline-passes-then-denied";

    private const string Base = "sim2real-behav-time-base";
    private const string Timed = "sim2real-behav-time-deadline";
    private const double WindowS = 120;
    private static readonly HashSet<string> Propagation = new() { "InvalidClientTokenId", "SignatureDoesNotMatch" };

    /// <summary>
    /// A DateLessThan aws:CurrentTime grant set to server time + 120 s is honoured before the deadline and
    /// AccessDenied after it (measured elapsed &gt;= 120 s), on the same principal and action, while an
    /// unconditioned grant on the same principal keeps working. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_condition_operators.html
    /// </summary>
    [Test]
    [DisplayName("iam.iam-eval-deep-iam-1-date-less-than-deadline-passes-then-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var user = FidelityContext.UniqueName("sim2real-behav-time-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var userArn = $"arn:aws:iam::{account}:user/{user}";

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = Base,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = userArn }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = Base }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }));
        var me = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        // Warm-up on the UNCONDITIONED grant: the key and base policy are live, three times running.
        var streak = new Dictionary<string, int> { ["n"] = 0 };

        async Task<int> Warm()
        {
            streak["n"] = await Outcome(() => me.GetUserAsync(new GetUserRequest { UserName = user })) == ("OK", null) ? streak["n"] + 1 : 0;
            return streak["n"];
        }

        await Poll(
            Warm,
            n => n >= 3,
            BudgetS(ctx, 120),
            intervalS: 1,
            description: "the minted user's unconditioned iam:GetUser grant becomes effective",
            ctx: ctx);

        // The deadline is anchored to the server's Date header rounded UP a second, with the monotonic
        // clock started before the request is sent, so elapsed time at denial is a lower bound.
        var tStart = FidelityTime.Monotonic();
        var clock = new ServerClock(me);
        await me.GetUserAsync(new GetUserRequest { UserName = user });
        Ensure(!string.IsNullOrEmpty(clock.Header), $"the response must carry a Date header");
        var serverNow = clock.Now;
        var createdAt = serverNow + TimeSpan.FromSeconds(1);
        var deadline = createdAt + TimeSpan.FromSeconds(WindowS);
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = Timed,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:ListUserTags",
                    ["Resource"] = userArn,
                    ["Condition"] = new JsonObject { ["DateLessThan"] = new JsonObject { ["aws:CurrentTime"] = Iso(deadline) } },
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = Timed }));

        async Task<(string, string?)> TimedCall()
        {
            return await Outcome(() => me.ListUserTagsAsync(new ListUserTagsRequest { UserName = user }));
        }

        double Elapsed()
        {
            return FidelityTime.Monotonic() - tStart;
        }

        // The new grant propagates per replica: a first success can be followed by a stale replica's
        // AccessDenied, so poll (well inside the window) for three consecutive successes.
        List<double> successes = [];

        async Task<int> ThreeInARow()
        {
            var got = await TimedCall();

            if (got == ("OK", null))
            {
                successes.Add(Math.Round(Elapsed(), 1));
            }
            else
            {
                successes.Clear();
            }

            return successes.Count;
        }

        await Poll(
            ThreeInARow,
            n => n >= 3,
            BudgetS(ctx, WindowS),
            intervalS: 1,
            description: $"three consecutive successes under DateLessThan {Iso(deadline)}",
            ctx: ctx);
        Ensure(successes.Count == 3, $"expected exactly three consecutive successes; got {Py.Repr(successes)}");
        Ensure(successes[^1] < WindowS, $"the three successes must all land inside the {WindowS}s window; elapsed {Py.Repr(successes)}");

        // Now wait for the deadline for real: the identical call, unchanged, until it is refused.
        var denied = await Poll(
            TimedCall,
            o => o.Item1 != "OK",
            BudgetS(ctx, WindowS + 60),
            intervalS: 1,
            description: $"the DateLessThan {Iso(deadline)} grant expiring",
            ctx: ctx);
        var deniedAt = Elapsed();
        var (code, message) = denied;
        Ensure(code == "AccessDenied", $"once aws:CurrentTime passes the deadline the call must be AccessDenied; got {Py.Repr(denied)}");
        var noAllow = $"User: {userArn} is not authorized to perform: iam:ListUserTags on resource: user {user} because no identity-based policy allows the iam:ListUserTags action";
        var expected = WithAuthorizationDetails(noAllow, message!);
        Ensure(message == expected, $"the expired grant must read as no applicable allow; got {Py.Repr(message)}");
        Ensure(
            deniedAt >= WindowS,
            $"the denial arrived at measured elapsed {deniedAt:F1}s, before the {WindowS}s deadline {Iso(deadline)} (created {Iso(createdAt)}, Date header {Py.Repr(clock.Header)})");

        // An expired deadline stays expired, and the denial is specific to the timed grant: the
        // unconditioned grant on the same principal is unaffected.
        var again = await TimedCall();
        Ensure(again.Item1 == "AccessDenied", $"a passed deadline must stay passed; got {Py.Repr(again)}");
        expected = WithAuthorizationDetails(noAllow, again.Item2!);
        Ensure(again.Item2 == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(again.Item2)}");
        var control = await Outcome(() => me.GetUserAsync(new GetUserRequest { UserName = user }));
        Ensure(control == ("OK", null), $"the unconditioned iam:GetUser grant must still work after the deadline; got {Py.Repr(control)}");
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

    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description, FidelityContext? ctx = null)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                if (ctx is not null && BudgetSpent(ctx))
                {
                    throw Fail($"{description}: the run budget ended first; not graded");
                }

                throw Fail($"{description} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// A poll's timeout: cap_s, bounded by the runner's remaining time less 5 s so the poll fails with its
    /// own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    /// <summary>
    /// True when the runner's remaining time, not the wait's own deadline, ended a capped wait.
    /// </summary>
    private static bool BudgetSpent(FidelityContext ctx)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is not null && left <= 6.0;
    }

    /// <summary>
    /// IAM's access-denied text: `base` followed by a pointer to the per-request authorization id, the one
    /// opaque token read back from the message; the console link names us-east-1.
    /// </summary>
    private static string WithAuthorizationDetails(string baseValue, string message)
    {
        var region = "us-east-1";
        var marker = "authorization id: ";
        var authId = !string.IsNullOrEmpty(message) && message.Contains(marker, StringComparison.Ordinal) ? Py.RSplit(message, marker, 1)[^1] : "<absent>";
        return $"{baseValue}. Go to https://{region}.console.aws.amazon.com/iam/home?region={region}#/authorization-details/{authId} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }

    private static string Iso(DateTimeOffset t)
    {
        return t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
}
