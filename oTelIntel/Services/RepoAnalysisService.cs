using System.Collections.Concurrent;
using System.Diagnostics;
using oTelIntel.Data;
using oTelIntel.Models;
using oTelIntel.Validation;

namespace oTelIntel.Services;

public class RepoAnalysisService(
    string reposBasePath,
    IServiceRepository serviceRepository,
    ILogger<RepoAnalysisService> logger)
{
    public record AnalysisResult(bool Success, int ServicesFound, string? ErrorMessage = null);

    private record DetectedService(string Name, string Path, string Language);

    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<int, SemaphoreSlim> _repoLocks = new();

    // -----------------------------------------------------------------------
    // Public entry points
    // -----------------------------------------------------------------------

    /// <summary>
    /// Attempts to delete the cloned repo directory.
    /// Returns null on success, or an error message if deletion fails
    /// (e.g. read-only git pack files on Windows).
    /// </summary>
    public string? DeleteRepoFiles(int repoId)
    {
        var repoPath = System.IO.Path.Combine(reposBasePath, repoId.ToString());
        if (!Directory.Exists(repoPath))
            return null;

        try
        {
            Directory.Delete(repoPath, recursive: true);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogWarning(ex, "Could not fully delete the files of repo {RepoId} at {RepoPath}", repoId, repoPath);
            return $"The repository was removed from the database but its source files at \"{repoPath}\" could not be fully deleted — some read-only git files may need to be removed manually.";
        }
        catch (IOException ex)
        {
            logger.LogWarning(ex, "Could not fully delete the files of repo {RepoId} at {RepoPath}", repoId, repoPath);
            return $"The repository was removed from the database but its source files at \"{repoPath}\" could not be fully deleted: {ex.Message}";
        }
    }

    /// <param name="sourcePath">
    /// The subdirectory, relative to the repo root, that analysis is limited to; null for the whole
    /// repository. Detected services keep paths relative to the repo root either way.
    /// </param>
    public async Task<AnalysisResult> AnalyseAsync(
        int repoId, string repoUrl, string? sourcePath = null, CancellationToken cancellationToken = default)
    {
        using var activity = Telemetry.Source.StartActivity("RepoAnalysis.Analyse");
        activity?.SetTag("repo.id", repoId);

        // Defence in depth: the URL may arrive here straight from the database
        // (e.g. the Analyse action) without ever passing through ViewModel validation.
        // Reject disallowed URLs before any git process is spawned.
        var urlError = GitUrlValidator.Validate(repoUrl);
        if (urlError is not null)
        {
            logger.LogWarning("Analysis of repo {RepoId} refused, URL {RepoUrl} is not allowed: {Reason}",
                repoId, UrlRedaction.Redact(repoUrl), urlError);
            activity?.SetStatus(ActivityStatusCode.Error, "Repository URL not allowed");
            return new AnalysisResult(false, 0, urlError);
        }

        // Same reasoning: a stored source directory never passed through ViewModel validation,
        // and it becomes part of a filesystem path.
        var sourcePathError = SourcePathValidator.Validate(sourcePath);
        if (sourcePathError is not null)
        {
            logger.LogWarning("Analysis of repo {RepoId} refused, source directory is not allowed: {Reason}",
                repoId, sourcePathError);
            activity?.SetStatus(ActivityStatusCode.Error, "Source directory not allowed");
            return new AnalysisResult(false, 0, sourcePathError);
        }
        sourcePath = SourcePathValidator.Normalise(sourcePath);
        if (sourcePath is not null)
            activity?.SetTag("repo.source_path", sourcePath);

        logger.LogInformation("Analysis started for repo {RepoId} ({RepoUrl}), source directory {SourcePath}",
            repoId, UrlRedaction.Redact(repoUrl), sourcePath ?? "(whole repository)");

        var semaphore = _repoLocks.GetOrAdd(repoId, _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            var result = await ExecuteCoreAsync(repoId, repoUrl, sourcePath, cancellationToken);

            activity?.SetTag("analysis.services_found", result.ServicesFound);
            if (result.Success)
            {
                activity?.SetStatus(ActivityStatusCode.Ok);
                logger.LogInformation("Analysis completed for repo {RepoId} — {ServiceCount} service(s) found", repoId, result.ServicesFound);
            }
            else
            {
                // The cause was already logged, with its exception, where it was caught.
                activity?.SetStatus(ActivityStatusCode.Error, "Analysis failed");
            }
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not handled here: the request pipeline logs it and shows the error page. Recorded on
            // the span so the trace shows where the analysis broke.
            activity.RecordFailure(ex);
            throw;
        }
        finally
        {
            semaphore.Release();
        }
    }

    /// <param name="sourcePath">Already validated and normalised by <see cref="AnalyseAsync"/>.</param>
    protected virtual async Task<AnalysisResult> ExecuteCoreAsync(
        int repoId, string repoUrl, string? sourcePath, CancellationToken cancellationToken)
    {
        var repoPath = System.IO.Path.Combine(reposBasePath, repoId.ToString());

        using (var cloneActivity = Telemetry.Source.StartActivity("RepoAnalysis.CloneOrPull"))
        {
            try
            {
                await CloneOrPullAsync(repoUrl, repoPath);
            }
            catch (Exception ex)
            {
                // git repeats the URL in its error output, so the message is redacted for the log,
                // the span and the user alike. The exception itself is not logged: its message is
                // that same unredacted text.
                var message = UrlRedaction.Redact(ex.Message);
                logger.LogError("Clone/pull failed for repo {RepoId} into {RepoPath} ({ExceptionType}): {GitError}",
                    repoId, repoPath, ex.GetType().Name, message);
                cloneActivity?.SetStatus(ActivityStatusCode.Error, "Clone/pull failed");
                cloneActivity?.SetTag("exception.type", ex.GetType().FullName);
                return new AnalysisResult(false, 0, $"Clone/pull failed: {message}");
            }
        }

        List<DetectedService> detected;
        using (var scanActivity = Telemetry.Source.StartActivity("RepoAnalysis.ScanForServices"))
        {
            try
            {
                var (scanRoot, scanRootError) = ResolveSourceDirectory(repoPath, sourcePath);
                if (scanRootError is not null)
                {
                    // Returned before the save, so the services from the last analysis are kept.
                    logger.LogWarning("Analysis of repo {RepoId} stopped: {Reason}", repoId, scanRootError);
                    scanActivity?.SetStatus(ActivityStatusCode.Error, "Source directory unusable");
                    return new AnalysisResult(false, 0, scanRootError);
                }

                detected = ScanForServices(repoPath, scanRoot!, sourcePath);
                scanActivity?.SetTag("analysis.services_found", detected.Count);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "Scanning repo {RepoId} at {RepoPath} for services failed", repoId, repoPath);
                scanActivity.RecordFailure(ex, "Scan failed");
                return new AnalysisResult(false, 0, "Scanning the repository for services failed — see the application logs for details.");
            }
        }

        var services = new List<Service>(detected.Count);
        using (var inspectActivity = Telemetry.Source.StartActivity("RepoAnalysis.InspectServices"))
        {
            foreach (var svc in detected)
            {
                var absPath = svc.Path == "."
                    ? repoPath
                    : System.IO.Path.Combine(repoPath, svc.Path.Replace('/', System.IO.Path.DirectorySeparatorChar));

                OtelInspectorService.InspectionResult otel;
                try
                {
                    otel = await OtelInspectorService.InspectAsync(absPath, svc.Language, logger);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // One unreadable service must not lose the others: it is saved without OTel details.
                    logger.LogWarning(ex, "Inspecting service {ServiceName} at {ServicePath} in repo {RepoId} failed; saved without OTel details",
                        svc.Name, absPath, repoId);
                    inspectActivity.RecordFailure(ex, "Inspection failed");
                    otel = new OtelInspectorService.InspectionResult(null, false, false, false);
                }

                services.Add(new Service
                {
                    RepoId          = repoId,
                    Name            = svc.Name,
                    Path            = svc.Path,
                    Language        = svc.Language,
                    OtelServiceName = otel.OtelServiceName,
                    HasTraces       = otel.HasTraces,
                    HasMetrics      = otel.HasMetrics,
                    HasLogs         = otel.HasLogs
                });
            }
        }

        using (var saveActivity = Telemetry.Source.StartActivity("RepoAnalysis.SaveServices"))
        {
            try
            {
                SaveServices(repoId, services);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Saving {ServiceCount} detected service(s) for repo {RepoId} failed", services.Count, repoId);
                saveActivity.RecordFailure(ex, "Save failed");
                return new AnalysisResult(false, 0,
                    "Saving the detected services failed, so the repository's service list may be incomplete. " +
                    "Run the analysis again — see the application logs for details.");
            }
        }

        return new AnalysisResult(true, detected.Count);
    }

    /// <summary>
    /// Replaces the repo's services. Not one transaction: a failure part-way leaves some saved,
    /// which the caller reports. Protected so tests can exercise the save failure path.
    /// </summary>
    protected virtual void SaveServices(int repoId, IReadOnlyList<Service> services)
    {
        serviceRepository.DeleteByRepoId(repoId);
        foreach (var service in services)
            serviceRepository.Insert(service);
    }

    // -----------------------------------------------------------------------
    // Git clone / pull
    // -----------------------------------------------------------------------

    /// <summary>Protected so tests can simulate git failures without a network.</summary>
    protected virtual async Task CloneOrPullAsync(string url, string path)
    {
        if (Directory.Exists(System.IO.Path.Combine(path, ".git")))
        {
            await RunGitAsync(["pull"], path);
        }
        else
        {
            Directory.CreateDirectory(path);
            await RunGitAsync(BuildCloneArguments(url, path), workingDir: null);
        }
    }

    /// <summary>
    /// Builds the discrete argv for a clone. Each element is passed to git unparsed
    /// (via <see cref="ProcessStartInfo.ArgumentList"/>), so the URL and path can never
    /// be re-split or re-interpreted as additional git arguments. Pure and testable.
    /// </summary>
    internal static IReadOnlyList<string> BuildCloneArguments(string url, string path) =>
        ["clone", url, path];

    private static async Task RunGitAsync(IReadOnlyList<string> arguments, string? workingDir)
    {
        var psi = new ProcessStartInfo("git")
        {
            RedirectStandardError = true,
            UseShellExecute       = false,
            CreateNoWindow        = true
        };

        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        // Constrain git's own transport handling so a validation miss still cannot reach
        // ext::/file:: transports, and never block on an interactive credential prompt.
        psi.Environment["GIT_ALLOW_PROTOCOL"]  = "https";
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";

        if (workingDir is not null)
            psi.WorkingDirectory = workingDir;

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start git process.");

        // Read stderr while git runs: if git fills the pipe buffer before exiting, waiting for the
        // exit first would block both processes until the timeout.
        var stderr = process.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(GitTimeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Otherwise git keeps running after the analysis has given up on it.
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"git {arguments[0]} did not finish within {GitTimeout.TotalMinutes:0} minutes and was stopped.");
        }

        if (process.ExitCode != 0)
        {
            var error = await stderr;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error)
                ? $"git {arguments[0]} returned a non-zero exit code."
                : error.Trim());
        }
    }

    // -----------------------------------------------------------------------
    // Service scanning
    // -----------------------------------------------------------------------

    /// <summary>
    /// The directory to scan: the repo root, or the source directory inside it. Returns an error
    /// when the source directory is missing, resolves outside the clone, or is reached through a
    /// symbolic link or junction (a repo can contain one pointing anywhere on this machine).
    /// </summary>
    /// <param name="sourcePath">Validated and normalised, or null for the whole repository.</param>
    internal static (string? Path, string? Error) ResolveSourceDirectory(string repoPath, string? sourcePath)
    {
        if (sourcePath is null)
            return (repoPath, null);

        var root = System.IO.Path.GetFullPath(repoPath);
        var current = root;
        foreach (var segment in sourcePath.Split('/'))
        {
            current = System.IO.Path.Combine(current, segment);

            if (!Directory.Exists(current))
                return (null, $"Source directory '{sourcePath}' was not found in the repository.");

            if (new DirectoryInfo(current).Attributes.HasFlag(FileAttributes.ReparsePoint))
                return (null, $"Source directory '{sourcePath}' is reached through a symbolic link, which analysis does not follow.");
        }

        // Validation already rules out '..', so this only fails if that rule is ever weakened.
        var full = System.IO.Path.GetFullPath(current);
        if (!full.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return (null, $"Source directory '{sourcePath}' resolves outside the repository.");

        return (full, null);
    }

    /// <param name="scanRoot">The repo root, or the source directory inside it.</param>
    /// <param name="sourcePath">The source directory relative to the repo root, or null.</param>
    private List<DetectedService> ScanForServices(string repoPath, string scanRoot, string? sourcePath)
    {
        var results = new List<DetectedService>();

        // Recursively walk subdirectories looking for service roots. Paths stay relative to the
        // repo root, so a service under a source directory is recorded as e.g. "src/cart".
        FindServices(repoPath, scanRoot, maxDepth: 5, results);

        // Fallback: the scanned directory is itself a single service
        if (results.Count == 0)
        {
            var rootLang = DetectLanguage(scanRoot);
            if (rootLang != null)
                results.Add(new DetectedService(System.IO.Path.GetFileName(scanRoot), sourcePath ?? ".", rootLang));
        }

        return results;
    }

    /// <summary>
    /// Recursively visits directories. When a directory looks like a service
    /// root it is recorded and we do NOT descend further into it. Otherwise
    /// we descend, allowing structures like  src/serviceA/, src/serviceB/.
    /// </summary>
    private void FindServices(
        string repoPath, string currentDir, int maxDepth, List<DetectedService> results)
    {
        if (maxDepth <= 0) return;

        foreach (var dir in Directory.GetDirectories(currentDir).Where(d => !IsIgnored(d)))
        {
            var lang = DetectLanguage(dir);

            if (lang != null)
            {
                results.Add(new DetectedService(
                    System.IO.Path.GetFileName(dir),
                    System.IO.Path.GetRelativePath(repoPath, dir).Replace('\\', '/'),
                    lang));
                // Don't descend into a recognised service directory
            }
            else
            {
                // Not a service root — recurse to find services inside
                FindServices(repoPath, dir, maxDepth - 1, results);
            }
        }
    }

    /// <summary>
    /// Determines the language for a candidate service directory.
    /// Returns null if the directory does not look like a service root,
    /// which causes the caller to recurse into it instead.
    ///
    /// Rule: a directory is a service root only if it has a project/manifest
    /// file directly inside it, OR it has a Dockerfile (in which case we also
    /// check entry-point files and one level of subdirectories as a fallback).
    /// A plain container directory (e.g. src/) with no Dockerfile of its own
    /// will therefore never be mistaken for a service.
    /// </summary>
    private string? DetectLanguage(string path)
    {
        // 1. Project / manifest file directly at this level
        var lang = DetectByProjectFile(path);
        if (lang != null) return lang;

        // 2. Only proceed further if there is a Dockerfile here —
        //    that is the definitive sign this directory is a service root.
        if (!HasDockerfile(path))
            return null;

        // 2a. Project file one level deeper (e.g. service/src/service.csproj)
        foreach (var sub in Directory.GetDirectories(path).Where(d => !IsIgnored(d)))
        {
            lang = DetectByProjectFile(sub);
            if (lang != null) return lang;
        }

        // 2b. Well-known entry-point files (app.js, app.py, main.go, …)
        lang = DetectByEntryPoint(path);
        if (lang != null) return lang;

        // 2c. Extension counting fallback
        return DetectByExtension(path) ?? "Docker";
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static bool IsIgnored(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        return name is ".git" or "node_modules" or "vendor" or "bin" or "obj"
                    or ".vs" or ".idea" or "__pycache__" or "dist" or "build"
                    or "gradle" or "gradle-wrapper";
    }

    private static bool HasDockerfile(string path) =>
        File.Exists(System.IO.Path.Combine(path, "Dockerfile")) ||
        File.Exists(System.IO.Path.Combine(path, "dockerfile"));

    private static string? DetectByProjectFile(string path)
    {
        // .NET / C#
        if (Directory.GetFiles(path, "*.csproj", SearchOption.TopDirectoryOnly).Any()) return "C#";
        if (Directory.GetFiles(path, "*.sln",   SearchOption.TopDirectoryOnly).Any()) return "C#";
        if (Directory.GetFiles(path, "*.slnx",  SearchOption.TopDirectoryOnly).Any()) return "C#";

        // Go
        if (File.Exists(System.IO.Path.Combine(path, "go.mod"))) return "Go";

        // Java / Kotlin
        if (File.Exists(System.IO.Path.Combine(path, "pom.xml"))) return "Java";
        if (Directory.GetFiles(path, "build.gradle*", SearchOption.TopDirectoryOnly).Any()) return "Java";

        // Rust
        if (File.Exists(System.IO.Path.Combine(path, "Cargo.toml"))) return "Rust";

        // JavaScript / TypeScript
        if (File.Exists(System.IO.Path.Combine(path, "package.json")))
            return File.Exists(System.IO.Path.Combine(path, "tsconfig.json")) ? "TypeScript" : "JavaScript";

        // Python
        if (File.Exists(System.IO.Path.Combine(path, "pyproject.toml"))) return "Python";
        if (File.Exists(System.IO.Path.Combine(path, "setup.py")))       return "Python";
        if (File.Exists(System.IO.Path.Combine(path, "requirements.txt"))) return "Python";

        // Ruby
        if (File.Exists(System.IO.Path.Combine(path, "Gemfile"))) return "Ruby";

        // Elixir
        if (File.Exists(System.IO.Path.Combine(path, "mix.exs"))) return "Elixir";

        // PHP
        if (File.Exists(System.IO.Path.Combine(path, "composer.json"))) return "PHP";

        // C++
        if (File.Exists(System.IO.Path.Combine(path, "CMakeLists.txt"))) return "C++";

        return null;
    }

    private static string? DetectByEntryPoint(string path)
    {
        string P(string f) => System.IO.Path.Combine(path, f);

        // JavaScript
        if (File.Exists(P("app.js")) || File.Exists(P("index.js")) ||
            File.Exists(P("server.js")) || File.Exists(P("main.js")))
            return "JavaScript";

        // TypeScript
        if (File.Exists(P("app.ts")) || File.Exists(P("index.ts")) ||
            File.Exists(P("server.ts")) || File.Exists(P("main.ts")))
            return "TypeScript";

        // Python
        if (File.Exists(P("app.py")) || File.Exists(P("main.py")) ||
            File.Exists(P("server.py")) || File.Exists(P("manage.py")))
            return "Python";

        // Go
        if (File.Exists(P("main.go"))) return "Go";

        // Ruby
        if (File.Exists(P("app.rb")) || File.Exists(P("config.ru"))) return "Ruby";

        return null;
    }

    private string? DetectByExtension(string path)
    {
        try
        {
            var dominant = Directory
                .EnumerateFiles(path, "*.*", SearchOption.AllDirectories)
                .Where(f => !f.Contains(".git") && !f.Contains("node_modules"))
                .Select(f => System.IO.Path.GetExtension(f).ToLowerInvariant())
                .Where(e => e is ".cs" or ".go" or ".java" or ".kt" or ".py"
                              or ".ts" or ".js" or ".rs" or ".rb" or ".ex" or ".php" or ".cpp")
                .GroupBy(e => e)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .FirstOrDefault();

            return dominant switch
            {
                ".cs"   => "C#",
                ".go"   => "Go",
                ".java" => "Java",
                ".kt"   => "Kotlin",
                ".py"   => "Python",
                ".ts"   => "TypeScript",
                ".js"   => "JavaScript",
                ".rs"   => "Rust",
                ".rb"   => "Ruby",
                ".ex"   => "Elixir",
                ".php"  => "PHP",
                ".cpp"  => "C++",
                _       => null
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The directory is then reported as a "Docker" service of unknown language.
            logger.LogWarning(ex, "Could not count source files under {Path} to detect its language", path);
            return null;
        }
    }
}
