namespace Trekky.Modules.GitHub.Domain;

/// <summary>Where one check run on a commit stands.</summary>
internal enum CheckRunState
{
    Running,
    Passed,
    Failed,
}
