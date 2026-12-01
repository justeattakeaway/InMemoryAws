// Translated from behavioral/s3/check_s3_txtsim_create_bucket_without_regional_constraint_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-create-bucket-without-regional-constraint-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimCreateBucketWithoutRegionalConstraintRejected
{
    /// <summary>
    /// CreateBucket at the us-west-2 endpoint with no LocationConstraint is
    /// IllegalLocationConstraintException and creates nothing; naming 'us-west-2' succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-create-bucket-without-regional-constraint-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Client("us-west-2");
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var name = $"{estate}-west";
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name)); // registered first, in case the reject is not

        var (code, _, message) = await S3Fidelity.BotoError(() => S3OldBucketsEstate.Create(s3, name, null), UnexpectedSuccess);
        Ensure(
            code == "IllegalLocationConstraintException",
            $"CreateBucket at us-west-2 with no constraint returned {Py.Repr(code)}; real S3 returns IllegalLocationConstraintException");
        Ensure(
            message == "The unspecified location constraint is incompatible for the region specific endpoint this request was sent to.",
            $"IllegalLocationConstraintException must carry S3's own message; got {Py.Repr(message)}");
        Ensure(!(await AllBucketNames(s3, estate)).Contains(name), $"the rejected CreateBucket must not create {Py.Repr(name)}");

        await S3OldBucketsEstate.Create(s3, name, "us-west-2");
        var loc = await S3OldBucketsEstate.Poll(
            () => LocationOrNone(ctx, name),
            v => v is not null,
            timeoutS: 60.0,
            intervalS: 1.0,
            description: $"{name} answers GetBucketLocation");
        Ensure(loc == "us-west-2", $"control: the constrained bucket must report 'us-west-2'; got {Py.Repr(loc)}");
    }

    /// <summary><c>_location_or_none(s3, name)</c>: the bucket's LocationConstraint, or None while it does not answer.</summary>
    private static async Task<string?> LocationOrNone(FidelityContext ctx, string name)
    {
        try
        {
            return (await Location(ctx, "us-west-2", name)).Constraint;
        }
        catch (FidelityAssertionException)
        {
            return null;
        }
    }
}
