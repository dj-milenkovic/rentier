using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Rentier.UnitTests.Desktop;

/// <summary>
/// Guards the build provenance of releases (#216): every published file is attested by a job
/// that holds the signing permission alone, the release verifies the attestations before it
/// publishes, and the command users are told to run matches the workflow that signs.
/// </summary>
public class ReleaseProvenanceContractTests
{
    private const string WORKFLOW_PATH = ".github/workflows/auto-release.yml";

    private static string ReleaseWorkflow() => RepositoryFiles.Read(WORKFLOW_PATH);

    /// <summary>One job's body: the lines under <c>  name:</c> that are indented further, or blank.</summary>
    private static string Job(string name)
    {
        var job = Regex.Match(ReleaseWorkflow(), $@"\n  {Regex.Escape(name)}:\n(?<body>(?:(?:    .*)?\n)*)");
        job.Success.Should().BeTrue($"{WORKFLOW_PATH} should have a '{name}' job");
        return job.Groups["body"].Value;
    }

    /// <summary>One step of a job, from its <c>- name:</c> line to the next step of that job.</summary>
    private static string Step(string job, string name)
    {
        var step = Regex.Match(Job(job), $@"- name: {Regex.Escape(name)}\n(?<body>(?:(?!\n\s*- name:).)*)",
            RegexOptions.Singleline);
        step.Success.Should().BeTrue($"the '{job}' job should have a '{name}' step");
        return step.Groups["body"].Value;
    }

    /// <summary>The <c>key: value</c> lines of a job's <c>permissions:</c> block, comments removed.</summary>
    private static IReadOnlyList<string> Permissions(string job) =>
        Regex.Match(Job(job), @"\n    permissions:\n(?<lines>(?:      .*\n)+)").Groups["lines"].Value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('#')[0].Trim())
            .ToList();

    /// <summary>The lines of a block scalar such as <c>files: |</c>.</summary>
    private static IReadOnlySet<string> BlockLines(string text, string key) =>
        Regex.Match(text, $@"\n(?<indent> +){Regex.Escape(key)}: \|\n(?<lines>(?:\k<indent>  .*\n)+)").Groups["lines"].Value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .ToHashSet();

    private static string JobNeeds(string job) =>
        Regex.Match(Job(job), @"^    needs: \[(?<needs>[^\]]*)\]", RegexOptions.Multiline).Groups["needs"].Value;

    [Fact]
    public void AttestJob_Permissions_AreOnlyWhatSigningNeeds()
    {
        // attestations: write stores the attestation; id-token: write gets the Sigstore certificate.
        // Anything more would be reachable by every step of the job.
        Permissions("attest").Should().BeEquivalentTo("contents: read", "id-token: write", "attestations: write");
    }

    [Fact]
    public void AttestJob_Actions_AreFirstPartyAndPinnedToACommit()
    {
        // Any step of this job can sign: only GitHub's own actions, at a fixed commit, run here.
        Regex.Matches(Job("attest"), @"uses: (\S+)").Select(m => m.Groups[1].Value)
            .Should().NotBeEmpty().And.OnlyContain(action => Regex.IsMatch(action, "^actions/[a-z-]+@[0-9a-f]{40}$"));
    }

    [Fact]
    public void IdTokenWrite_IsGrantedOnlyToTheAttestJob()
    {
        // A job that runs a third-party action (the release job runs action-gh-release) must not be
        // able to sign: it could swap a file and attest the swap. That includes a workflow-wide grant.
        var workflow = ReleaseWorkflow();
        var holders = Regex.Matches(workflow, @"^\s*id-token: write", RegexOptions.Multiline)
            .Select(m => Regex.Matches(workflow[..m.Index], @"^(  [a-z][a-z0-9-]*|[a-z]+):\s*$", RegexOptions.Multiline)
                .Last().Groups[1].Value.Trim());

        holders.Should().Equal("attest");
    }

    [Fact]
    public void AttestStep_DryRun_IsSkipped()
    {
        // A dry run may run on any branch: it must never mint provenance for bytes nobody releases.
        Step("attest", "Attest build provenance").Should().Contain("if: ${{ !inputs.dry_run }}");
    }

    [Fact]
    public void AttestStep_Subjects_AreThePublishedFiles()
    {
        // The release verifies each published file at run time; this catches a drift before that.
        var published = BlockLines(Step("release", "Create GitHub Release"), "files")
            .Where(path => path != "dist/SHA256SUMS.txt");

        BlockLines(Step("attest", "Attest build provenance"), "subject-path").Should().BeEquivalentTo(published);
    }

    [Fact]
    public void ReleaseJob_NeedsTheAttestJob()
    {
        JobNeeds("release").Split(',', StringSplitOptions.TrimEntries).Should().Contain("attest");
    }

    [Fact]
    public void VerifyProvenanceStep_RunsBeforeTheReleaseIsCreated()
    {
        var release = Job("release");

        release.IndexOf("- name: Verify build provenance", StringComparison.Ordinal)
            .Should().BeInRange(0, release.IndexOf("- name: Create GitHub Release", StringComparison.Ordinal));
    }

    [Fact]
    public void VerifyProvenanceStep_DryRun_IsSkipped()
    {
        // A dry run attests nothing, so there is nothing to verify.
        Step("release", "Verify build provenance").Should().Contain("if: ${{ !inputs.dry_run }}");
    }

    [Fact]
    public void VerifyProvenanceStep_ChecksEveryChecksummedFile()
    {
        // SHA256SUMS.txt lists exactly the published files apart from itself.
        Step("release", "Verify build provenance").Should().Contain("done < SHA256SUMS.txt");
    }

    [Fact]
    public void ReleaseBranchCheck_RealRelease_RequiresMain()
    {
        // Users verify with --source-ref refs/heads/main: a release from another branch would fail that.
        Step("compute-version", "Check release branch").Should().Contain("\"$REF\" != \"refs/heads/main\"");
    }

    [Fact]
    public void ReleaseBranchCheck_DryRun_IsSkipped()
    {
        Step("compute-version", "Check release branch").Should().Contain("if: ${{ !inputs.dry_run }}");
    }

    public static TheoryData<string> VerificationInstructions() => new()
    {
        "SECURITY.md",
        "docs/en-US/GETTING-STARTED.md",
        "docs/sr-RS/PRVI-KORACI.md",
        "release:Generate release notes",
        "release:Verify build provenance",
    };

    private static string Instructions(string source) =>
        source.Split(':') is [var job, var step] ? Step(job, step) : RepositoryFiles.Read(source);

    [Theory]
    [MemberData(nameof(VerificationInstructions))]
    public void VerificationInstructions_NameTheReleaseWorkflow(string source)
    {
        // The signer must be the workflow that attests; a renamed workflow fails every documented check.
        Instructions(source).Should().MatchRegex($@"--signer-workflow \S+/{Regex.Escape(WORKFLOW_PATH)}\b");
    }

    [Theory]
    [MemberData(nameof(VerificationInstructions))]
    public void VerificationInstructions_PinTheMainBranch(string source)
    {
        // --signer-workflow alone accepts the same workflow file run from any branch.
        Instructions(source).Should().Contain("--source-ref refs/heads/main");
    }
}
