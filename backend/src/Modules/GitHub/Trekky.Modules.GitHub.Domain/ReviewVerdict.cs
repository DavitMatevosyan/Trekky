namespace Trekky.Modules.GitHub.Domain;

/// <summary>One review of a pull request: who wrote it, what it concluded and when.</summary>
internal sealed record ReviewVerdict(string Reviewer, ReviewState State, DateTimeOffset SubmittedAt);
