using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml;
using LogSyncMod.AutoTest;
using LogSyncMod.AutoTest.Scenarios;

namespace RimDevTools;

public static class TestCommand
{
    internal static TimeSpan? HeartbeatTimeoutOverride { get; set; }

    public static async Task<int> CleanupAsync(string[] args, CancellationToken cancellationToken = default)
    {
        const string command = "test cleanup";
        var context = CliApplication.RequireProject(command, out var code);
        if (context is null) return code;

        var modsConfigValidation = GameEnvironment.ValidateModsConfig(context);
        if (!modsConfigValidation.Ok)
            return CliResult.WriteFailure(command, ExitCodes.MissingDependency, modsConfigValidation.Code!, modsConfigValidation.Message!, context.Root, modsConfigValidation.Details);

        var dryRun = CliArgs.Has(args, "--dry-run");
        var statusOnly = CliArgs.Has(args, "--status");
        var verbose = CliArgs.Has(args, "--verbose");
        var configDirectory = GameEnvironment.ConfigDirectory(context)!;
        if (statusOnly)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var transactionStatus = await TransactionRecovery.CleanupAsync(configDirectory, modsConfigValidation.Path!, dryRun: true);
            IReadOnlyList<DeploymentArtifactAction> deploymentArtifacts = [];
            var environment = RimWorldEnvironmentResolver.Resolve(context);
            if (environment.References.RimWorldDirectory is { } statusRimWorldDirectory && !string.IsNullOrWhiteSpace(context.Config.ModName))
            {
                var modsRoot = Path.GetFullPath(Path.Combine(statusRimWorldDirectory, "Mods"));
                var target = Path.GetFullPath(Path.Combine(modsRoot, context.Config.ModName));
                if (PathSafety.IsWithin(target, modsRoot))
                    deploymentArtifacts = DeploymentArtifactRecovery.Plan(modsRoot, target, context.Config.CurrentPackageId(context.Root));
            }

            var gameRunning = ProcessUtil.IsRimWorldRunning();
            var environmentBusy = EnvironmentLock.IsBusy(configDirectory);
            var lockPath = Path.Combine(configDirectory, "RimDevTools.lock.json");
            var lockInfo = verbose
                ? EnvironmentLock.ReadInfo(lockPath)
                : environmentBusy ? SummarizeLockInfo(lockPath) : null;
            var found = transactionStatus.Found || deploymentArtifacts.Count > 0;
            object transactions = verbose
                ? transactionStatus.Items
                : transactionStatus.Items.Take(10).Select(item => new
                {
                    runId = Path.GetFileName(item.Directory),
                    item.Status,
                    item.Message
                }).ToArray();
            object artifactSummary = verbose
                ? deploymentArtifacts
                : deploymentArtifacts
                    .GroupBy(item => new { item.Kind, item.Action })
                    .Select(group => new { group.Key.Kind, group.Key.Action, count = group.Count() })
                    .ToArray();
            var attention = deploymentArtifacts
                .Where(item => item.Action is "retain" or "failed")
                .Select(item => new { item.Path, item.Kind, item.Action, item.Reason })
                .ToArray();
            return CliResult.WriteSuccess(command, context.Root, new
            {
                status = true,
                gameRunning,
                environmentBusy,
                lockPath = verbose ? lockPath : null,
                lockInfo,
                found,
                recoverable = transactionStatus.Ok && deploymentArtifacts.All(item => item.Action != "retain"),
                transactionCount = transactionStatus.Items.Count,
                transactionsTruncated = !verbose && transactionStatus.Items.Count > 10,
                deploymentArtifactCount = deploymentArtifacts.Count,
                transactions,
                deploymentArtifacts = artifactSummary,
                attentionCount = attention.Length,
                attention = verbose ? attention : attention.Take(10).ToArray(),
                nextCommand = found
                    ? environmentBusy ? "请等待当前 RimDevTools 操作释放环境锁后重试"
                    : gameRunning ? "请等待 RimWorld 完全退出后执行 RimDevTools.exe test cleanup --dry-run"
                    : "RimDevTools.exe test cleanup --dry-run"
                    : null
            });
        }

        var runId = Guid.NewGuid().ToString("N");
        EnvironmentLock? gate = null;
        try
        {
            if (!dryRun)
            {
                gate = EnvironmentLock.TryAcquire(configDirectory, command, context.Root, runId, out var busyInfo);
                if (gate is null)
                    return CliResult.WriteFailure(command, ExitCodes.Busy, "ENVIRONMENT_BUSY", "RimWorld 环境正被占用", context.Root, new { busyInfo });

                if (ProcessUtil.IsRimWorldRunning())
                    return CliResult.WriteFailure(command, ExitCodes.Busy, "GAME_RUNNING_CLEANUP_REFUSED", "RimWorld 仍在运行，拒绝清理事务；请等待游戏完全退出后重试", context.Root);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var summary = await TransactionRecovery.CleanupAsync(configDirectory, modsConfigValidation.Path!, dryRun);
            IReadOnlyList<DeploymentArtifactAction> artifactResults = [];
            var environment = RimWorldEnvironmentResolver.Resolve(context);
            if (environment.References.RimWorldDirectory is { } rimWorldDirectory && !string.IsNullOrWhiteSpace(context.Config.ModName))
            {
                var modsRoot = Path.GetFullPath(Path.Combine(rimWorldDirectory, "Mods"));
                var target = Path.GetFullPath(Path.Combine(modsRoot, context.Config.ModName));
                if (PathSafety.IsWithin(target, modsRoot))
                {
                    var artifactPlan = DeploymentArtifactRecovery.Plan(modsRoot, target, context.Config.CurrentPackageId(context.Root));
                    artifactResults = dryRun ? artifactPlan : DeploymentArtifactRecovery.Execute(modsRoot, target, artifactPlan);
                }
            }

            var allOk = summary.Ok && artifactResults.All(x => x.Action != "failed");
            object transactions = verbose
                ? summary.Items
                : summary.Items.Take(10).Select(item => new
                {
                    runId = Path.GetFileName(item.Directory),
                    item.Status,
                    item.Message
                }).ToArray();
            object artifactSummary = verbose
                ? artifactResults
                : artifactResults
                    .GroupBy(item => new { item.Kind, item.Action })
                    .Select(group => new { group.Key.Kind, group.Key.Action, count = group.Count() })
                    .ToArray();
            var attention = artifactResults
                .Where(item => item.Action is "retain" or "failed")
                .Select(item => new { item.Path, item.Kind, item.Action, item.Reason })
                .ToArray();
            var result = new
            {
                dryRun,
                runId,
                found = summary.Found || artifactResults.Count > 0,
                ok = allOk,
                transactionCount = summary.Items.Count,
                transactionsTruncated = !verbose && summary.Items.Count > 10,
                deploymentArtifactCount = artifactResults.Count,
                transactions,
                deploymentArtifacts = artifactSummary,
                attentionCount = attention.Length,
                attention = verbose ? attention : attention.Take(10).ToArray()
            };
            return allOk
                ? CliResult.WriteSuccess(command, context.Root, result)
                : CliResult.WriteFailure(command, ExitCodes.TaskFailed, "TRANSACTION_CLEANUP_INCOMPLETE", "部分事务无法安全清理，已保留现场", context.Root, result);
        }
        finally
        {
            gate?.Dispose();
        }
    }

    public static async Task<int> SettingsAsync(string[] args, CancellationToken cancellationToken = default)
    {
        const string command = "test settings";
        var verbose = CliArgs.Has(args, "--verbose");
        var context = CliApplication.RequireProject(command, out var code);
        if (context is null) return code;
        var templateError = ProjectTemplatePreflight.Validate(context);
        if (templateError is not null)
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, templateError.Code, templateError.Message, context.Root, templateError.Details);
        var settingsEnvironment = RimWorldEnvironmentResolver.Resolve(context);
        var settingsHostError = TestHostResolver.Resolve(settingsEnvironment, context.Config.GameVersion).Validate("quick");
        if (settingsHostError is not null)
            return CliResult.WriteFailure(command, ExitCodes.MissingDependency, settingsHostError.Code, settingsHostError.Message, context.Root);
        var modsConfigValidation = GameEnvironment.ValidateModsConfig(context);
        if (!modsConfigValidation.Ok)
            return CliResult.WriteFailure(command, ExitCodes.MissingDependency, modsConfigValidation.Code!, modsConfigValidation.Message!, context.Root, modsConfigValidation.Details);
        var configDirectory = GameEnvironment.ConfigDirectory(context)!;

        var runId = Guid.NewGuid().ToString("N");
        using var gate = EnvironmentLock.TryAcquire(configDirectory, command, context.Root, runId, out var busyInfo);
        if (gate is null)
            return CliResult.WriteFailure(command, ExitCodes.Busy, "ENVIRONMENT_BUSY", "RimWorld 环境正被占用", context.Root, new { busyInfo });

        if (!await ProcessUtil.WaitForRimWorldExitAsync(context.Config.Timeouts.ExistingGameExit, context.Config.Timeouts.PostExitDelay, cancellationToken))
            return CliResult.WriteFailure(command, ExitCodes.Timeout, "GAME_EXIT_TIMEOUT", "等待已有 RimWorld 退出超时", context.Root);

        var recovery = await TransactionRecovery.RecoverAsync(configDirectory);
        if (!recovery.Ok)
            return CliResult.WriteFailure(command, ExitCodes.TaskFailed, recovery.Error!.Code, recovery.Error.Message, context.Root, recovery.Error.Details);

        var artifacts = TestArtifactPaths.Create(context);
        try
        {
            var changed = await SettingsEditor.UpdateAsync(context, "quick", muteAudio: false, artifacts: artifacts);
            return CliResult.WriteSuccess(command, context.Root, new
            {
                runId,
                settingsPath = GameEnvironment.LogSyncSettingsPath(context),
                changed,
                recoveredTransaction = recovery.Found,
                details = verbose ? new
                {
                    syncLogPath = SettingsEditor.SyncLogPath(context),
                    autoTestOutputPath = SettingsEditor.AutoTestOutputPath(context),
                    keywordCount = context.Config.LogKeywords.Count
                } : null
            });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return CliResult.WriteFailure(command, ExitCodes.TaskFailed, "SETTINGS_UPDATE_FAILED", ex.Message, context.Root);
        }
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        const string command = "test run";
        var verbose = CliArgs.Has(args, "--verbose");
        var context = CliApplication.RequireProject(command, out var code);
        if (context is null) return code;
        var mode = CliArgs.Value(args, "--mode")?.ToLowerInvariant() ?? "quick";
        if (CliArgs.Has(args, "--quick-start") && mode != "manual") return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "INVALID_ARGUMENT", "--quick-start 只适用于 manual 测试", context.Root);
        if (mode is not ("quick" or "manual" or "auto" or "groupcombat" or "arena"))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "MODE_INVALID", $"不支持的测试模式: {mode}", context.Root);
        var validateOnly = CliArgs.Has(args, "--validate-only");
        if (validateOnly)
        {
            var unsupported = CliArgs.OptionNames(command).Where(o => CliArgs.Has(args, o) && o is not ("--validate-only" or "--mode" or "--scenario-path" or "--scenario-only" or "--test-name" or "--verbose" or "--active-mods-file")).ToArray();
            if (unsupported.Length > 0)
                return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "INVALID_ARGUMENT", "--validate-only 不接受执行参数：" + string.Join(", ", unsupported), context.Root);
            if (string.IsNullOrWhiteSpace(CliArgs.Value(args, "--scenario-path")))
                return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "SCENARIO_PATH_REQUIRED", "--validate-only 必须同时提供 --scenario-path 和匹配的 --mode", context.Root);
        }
        ScenarioPlan? scenarioPlan = null;
        ScenarioValidation? scenarioValidation = null;
        var scenarioPath = CliArgs.Value(args, "--scenario-path");
        var scenarioModListOverride = CliArgs.Value(args, "--active-mods-file") is { } scenarioModsValue
            ? Path.GetFullPath(scenarioModsValue, context.Root) : null;
        string? embeddedModListPath = null;
        if (mode is "groupcombat" or "arena" && (string.IsNullOrWhiteSpace(scenarioPath) || CliArgs.Values(args, "--test-name").Count == 0))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, mode == "arena" ? "ARENA_NAME_REQUIRED" : "GROUPCOMBAT_NAME_REQUIRED", "群战/擂台必须同时提供 --scenario-path 和 --test-name，显式指名测试定义", context.Root);
        if (mode is "groupcombat" or "arena" && CliArgs.Has(args, "--scenario-only"))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "INVALID_ARGUMENT", "--scenario-only 属于普通回归入口；群战/擂台本身为独立评测", context.Root);
        if (scenarioPath is not null || CliArgs.Has(args, "--scenario-only") || CliArgs.Has(args, "--test-name"))
        {
            if (mode is not ("auto" or "groupcombat" or "arena") || context.Config.GameVersion != "1.7")
                return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "SCENARIO_BACKEND_UNSUPPORTED", "外部场景首版仅支持 1.7 的 auto/groupcombat/arena 模式", context.Root);
            if (string.IsNullOrWhiteSpace(scenarioPath))
                return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "SCENARIO_PATH_REQUIRED", "--scenario-only 必须同时提供 --scenario-path", context.Root);
            scenarioValidation = ScenarioPreflight.Validate(scenarioPath, mode, CliArgs.Values(args, "--test-name"), out scenarioPlan, context.Root,
                mode is "groupcombat" or "arena" ? scenarioModListOverride : null);
            if (!scenarioValidation.Valid)
            {
                var issue = scenarioValidation.Diagnostics.First(d => d.Severity == "error");
                return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, issue.Code, issue.Message, context.Root, new { validation = scenarioValidation }, scenarioValidation.Warnings);
            }
            scenarioPlan!.ScenarioOnly = CliArgs.Has(args, "--scenario-only");
            if (mode is "groupcombat" or "arena")
            {
                var declaredPaths = scenarioPlan.Inputs.Select(input => input.ModListPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (declaredPaths.Any(string.IsNullOrWhiteSpace))
                    return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "SCENARIO_MOD_LIST_REQUIRED", "旧版群战/比赛 XML 缺少根节点 modList。请直接将模组列表路径写入对应 XML 文件根节点；启动时无需重复传入路径。", context.Root, new { scenarioPath });
                if (declaredPaths.Length != 1 && !CliArgs.Has(args, "--active-mods-file"))
                    return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "SCENARIO_MOD_LIST_CONFLICT", "本次目录运行包含指向不同模组列表文件的 XML。一次游戏启动只能使用一份列表，请按模组列表拆分运行，或使用 --active-mods-file 显式覆盖。", context.Root, new { scenarioPath, modLists = declaredPaths });
                embeddedModListPath = declaredPaths.FirstOrDefault();
            }
        }
        if (validateOnly)
            return CliResult.WriteSuccess(command, context.Root, new { mode, validation = scenarioValidation }, scenarioValidation?.Warnings);
        if (mode is "groupcombat" or "arena")
        {
            var selectedModListPath = scenarioModListOverride ?? embeddedModListPath;
            if (selectedModListPath is not null && !File.Exists(selectedModListPath))
                return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "MODS_FILE_NOT_FOUND", "XML 根节点 modList 或 --active-mods-file 指向的模组列表文件不存在: " + selectedModListPath, context.Root, new { modListPath = selectedModListPath });
        }
        var templateError = ProjectTemplatePreflight.Validate(context);
        if (templateError is not null)
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, templateError.Code, templateError.Message, context.Root, templateError.Details);
        var modsConfigValidation = GameEnvironment.ValidateModsConfig(context);
        if (!modsConfigValidation.Ok)
            return CliResult.WriteFailure(command, ExitCodes.MissingDependency, modsConfigValidation.Code!, modsConfigValidation.Message!, context.Root, scenarioValidation is null ? modsConfigValidation.Details : new { validation = scenarioValidation, environment = modsConfigValidation.Details }, scenarioValidation?.Warnings);
        var configDirectory = GameEnvironment.ConfigDirectory(context)!;
        var modsConfigPath = modsConfigValidation.Path!;
        var logSyncSettingsPath = GameEnvironment.LogSyncSettingsPath(context)!;

        var verifyWorkshopAssets = CliArgs.Has(args, "--verify-workshop-assets");
        if (verifyWorkshopAssets && (mode != "quick" || context.Config.GameVersion != "1.7"))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "INVALID_ARGUMENT", "--verify-workshop-assets 仅支持 1.7 的 quick 测试", context.Root);
        if (!AutoTestSelectionParser.TryParse(args, mode, out var selection, out var selectionError))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "INVALID_ARGUMENT", selectionError!, context.Root);
        if (CliArgs.Has(args, "--batch-size") && mode != "auto")
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "INVALID_ARGUMENT", "--batch-size 仅适用于 --mode auto", context.Root);
        if (CliArgs.Has(args, "--sync-source") && !CliArgs.Has(args, "--deploy"))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "SYNC_SOURCE_REQUIRES_DEPLOY", "--sync-source 必须与 --deploy 一起使用", context.Root);
        if (!CliArgs.TryPositiveInt(args, "--timeout-seconds", scenarioPlan?.Arena?.DefaultDeadlineSeconds ?? context.Config.Timeouts.MaxWait, out var timeout, out var timeoutError))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "TIMEOUT_INVALID", timeoutError!, context.Root);
        int? batchSize = null;
        if (mode == "auto")
        {
            if (!CliArgs.TryPositiveInt(args, "--batch-size", 40, out var parsedBatchSize, out var batchSizeError))
                return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "BATCH_SIZE_INVALID", batchSizeError!, context.Root);
            batchSize = parsedBatchSize;
        }
        var isolation = IsolatedDesktopOptions.Resolve(context.Config, mode, args, out var isolationError);
        if (isolation is null)
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, isolationError!.Code, isolationError.Message, context.Root);

        var targetPackageId = CliArgs.Value(args, "--target-package-id")?.Trim();
        if (string.IsNullOrWhiteSpace(targetPackageId)) targetPackageId = context.Config.CurrentPackageId(context.Root);
        if (string.IsNullOrWhiteSpace(targetPackageId))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "TARGET_PACKAGE_ID_MISSING", "无法确定自动测试目标；请提供 --target-package-id", context.Root);
        if (!RimWorldGameLayout.TryGet(context.Config.GameVersion, out _))
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, "GAME_VERSION_UNSUPPORTED", $"不支持 game_version={context.Config.GameVersion ?? "未配置"}", context.Root);
        var environment = RimWorldEnvironmentResolver.Resolve(context);
        var gamePath = environment.References.ExecutablePath;
        if (gamePath is null || !File.Exists(gamePath))
            return CliResult.WriteFailure(command, ExitCodes.MissingDependency, "GAME_VERSION_MISMATCH", RimWorldGameLayout.ValidateGameDirectory(context.Config.RimWorldDir, context.Config.GameVersion) ?? "未能解析与所选版本匹配的 RimWorld 可执行文件", context.Root, new { expectedGameVersion = context.Config.GameVersion, configured = context.Config.RimWorldDir, diagnostics = environment.Steam.Diagnostics });
        var testHost = TestHostResolver.Resolve(environment, context.Config.GameVersion);
        var testHostError = testHost.Validate(mode);
        if (testHostError is not null)
            return CliResult.WriteFailure(command, ExitCodes.MissingDependency, testHostError.Code, testHostError.Message, context.Root, new { gameVersion = context.Config.GameVersion, logSyncPath = testHost.LogSyncAssemblyPath, autoTestPath = testHost.AutoTestAssemblyPath });
        var steam = SteamSessionGuard.CheckForLaunch();
        if (!steam.IsRunning)
            return CliResult.WriteFailure(command, ExitCodes.GameFailed, steam.Code, steam.Message, context.Root, new { steam.IsRunning, steam.SteamRoot, steam.LoginUsersPath });

        var modsFile = scenarioModListOverride ?? embeddedModListPath;
        var modList = ModListParser.Resolve(context, modsFile, targetPackageId, out var modError);
        if (modList is null)
            return CliResult.WriteFailure(command, ExitCodes.InvalidArguments, modError!.Code, modError.Message, context.Root, modError.Details);
        var dependencyWarnings = modList.DependencyWarnings
            .Select(ModDependencyInspector.FormatWarning)
            .ToArray();
        var runWarnings = dependencyWarnings.Concat(scenarioValidation?.Warnings ?? []).ToArray();
        var runId = Guid.NewGuid().ToString("N");
        using var gate = EnvironmentLock.TryAcquire(configDirectory, command, context.Root, runId, out var busyInfo);
        if (gate is null)
            return CliResult.WriteFailure(command, ExitCodes.Busy, "ENVIRONMENT_BUSY", "RimWorld 环境正被占用", context.Root, new { busyInfo });

        if (!await ProcessUtil.WaitForRimWorldExitAsync(context.Config.Timeouts.ExistingGameExit, context.Config.Timeouts.PostExitDelay, cancellationToken))
            return CliResult.WriteFailure(command, ExitCodes.Timeout, "GAME_EXIT_TIMEOUT", "等待已有 RimWorld 退出超时", context.Root);

        var recovery = await TransactionRecovery.RecoverAsync(configDirectory);
        if (!recovery.Ok)
            return CliResult.WriteFailure(command, ExitCodes.TaskFailed, recovery.Error!.Code, recovery.Error.Message, context.Root, recovery.Error.Details);
        var assetTestTarget = Path.Combine(environment.References.RimWorldDirectory!, "Mods", context.Config.ModName!);
        WorkshopAssetVerificationScope.RestorePending(context, assetTestTarget);

        if (CliArgs.Has(args, "--deploy"))
        {
            var deployArgs = new List<string> { "deploy" };
            if (CliArgs.Has(args, "--sync-source")) deployArgs.Add("--sync-source");
            var deploy = await DeployCommand.ExecuteAsync(deployArgs.ToArray(), cancellationToken, environmentPrepared: true, verbose: verbose);
            if (!deploy.Ok)
                return CliResult.WriteFailure(command, deploy.ExitCode, "DEPLOY_FAILED", "测试前部署失败", context.Root, new { deploy.Error, dependencyWarnings }, runWarnings);
        }

        var artifacts = TestArtifactPaths.Create(context, mode);
        var syncLogPath = artifacts.SyncLogPath;
        var outputPath = artifacts.AutoTestOutputPath;
        ConfigTransaction? transaction = null;
        GameProcessSession? gameSession = null;
        WorkshopAssetVerificationScope? assetScope = null;
        TestOutcome outcome = TestOutcome.Failure(ExitCodes.GameFailed, "TEST_FAILED", "测试尚未完成");
        var gameExited = true;
        int? gameProcessId = null;
        var resultSnapshot = AutoResultValidator.Snapshot(outputPath);
        var logOffset = 0L;
        try
        {
            // Keep the target version after cleanup by updating it before the transaction snapshot.
            ModListParser.UpdateGameVersion(modsConfigPath, context.Config.GameVersion!);
            transaction = await ConfigTransaction.CreateAsync(
                configDirectory,
                runId,
                [modsConfigPath, logSyncSettingsPath]);
            await transaction.WriteAllTextAsync(modsConfigPath, ModListParser.Render(modsConfigPath, modList.Mods));
            await SettingsEditor.UpdateAsync(context, mode, transaction, runId, targetPackageId, muteAudio: mode is not ("manual" or "arena"), scopes: selection.Scopes, hasExplicitScopes: selection.HasExplicitScopes, defNames: selection.DefNames, batchSize: batchSize, artifacts: artifacts, scenarioPlan: scenarioPlan);

            var gameArguments = new List<string> { "-popupwindow" };
            if (mode is "auto" or "groupcombat" or "arena" || mode == "manual" && CliArgs.Has(args, "--quick-start")) gameArguments.Add("quicktest");
            if (verifyWorkshopAssets)
            {
                assetScope = await WorkshopAssetVerificationScope.BeginAsync(context, runId, cancellationToken);
                gameArguments.Add("--rimdevtools-verify-workshop-assets=" + assetScope.RequestPath);
            }
            var deadline = DateTimeOffset.UtcNow.AddSeconds(timeout);
            gameSession = GameProcessLauncher.Start(gamePath, environment.References.RimWorldDirectory, gameArguments, isolation.Enabled, runId, keepAlive: mode == "arena");
            gameProcessId = gameSession.Process.Id;
            if (mode == "auto") LastAutoTestProject.Record(context, configDirectory, runId);
            outcome = await WaitForModeAsync(mode, gameSession.Process, timeout, syncLogPath, logOffset, outputPath, targetPackageId, runId, resultSnapshot, cancellationToken, verbose, scenarioPlan);
            if (verifyWorkshopAssets && outcome.Ok && !await WorkshopAssetVerificationScope.WaitForSignalAsync(syncLogPath, runId, deadline, cancellationToken))
                outcome = TestOutcome.Failure(ExitCodes.GameFailed, "WORKSHOP_ASSET_VERIFICATION_FAILED", "未取得本轮游戏资源包读取成功信号");
        }
        catch (OperationCanceledException)
        {
            outcome = TestOutcome.Failure(ExitCodes.Cancelled, "CANCELLED", "操作已取消");
        }
        catch (GameProcessLaunchException ex)
        {
            outcome = TestOutcome.Failure(ExitCodes.GameFailed, ex.Code, ex.Message, new { ex.NativeError });
        }
        catch (Exception ex)
        {
            outcome = TestOutcome.Failure(ExitCodes.GameFailed, "TEST_FAILED", ex.Message);
        }
        finally
        {
            if (gameSession is not null)
            {
                if (mode == "arena")
                {
                    // Successful schedules exit natively after flushing their artifacts.
                    // Failure paths leave the game available for inspection; never force-kill it.
                    if (outcome.Ok && !gameSession.Process.HasExited)
                        await Task.WhenAny(gameSession.Process.WaitForExitAsync(), Task.Delay(TimeSpan.FromSeconds(10)));
                    gameExited = gameSession.Process.HasExited;
                    if (outcome.Ok && !gameExited)
                        outcome = TestOutcome.Failure(ExitCodes.Timeout, "ARENA_EXIT_TIMEOUT", "擂台已完成，但游戏未按时正常退出，已保留游戏与配置事务");
                }
                else
                {
                    var termination = await ProcessUtil.TerminateAsync(gameSession.Process);
                    if (!termination.Exited)
                    {
                        gameExited = false;
                        outcome = TestOutcome.Failure(ExitCodes.TaskFailed, "GAME_TERMINATION_FAILED", $"无法终止 RimWorld，已保留配置事务: {termination.Error}");
                    }
                }
                gameSession.Dispose();
                if (gameExited && gameSession.CleanupError is { } cleanupError)
                    outcome = TestOutcome.Failure(ExitCodes.TaskFailed, "ISOLATED_DESKTOP_CLEANUP_FAILED", "无法关闭隔离桌面", new { nativeError = cleanupError });
            }
        }

        var artifactPaths = new
        {
            directoryPath = artifacts.DirectoryPath,
            syncLogPath = artifacts.SyncLogPath,
            autoTestOutputPath = artifacts.AutoTestOutputPath
        };
        var logSummary = TestLogSummary.Read(syncLogPath, gameExited);

        if (!gameExited && mode != "arena")
            return CliResult.WriteFailure(command, outcome.ExitCode, outcome.Code, outcome.Message, context.Root, new
            {
                runId,
                mode,
                validation = scenarioValidation,
                artifacts = artifactPaths,
                logSummary,
                batchSize,
                activeModCount = modList.Mods.Count,
                additions = verbose ? modList.Additions : null,
                mods = verbose ? modList.Mods : null,
                dependencyWarnings,
                isolatedDesktop = isolation.Enabled,
                isolatedDesktopSource = isolation.Source,
                transactionRetained = transaction is not null
            }, runWarnings);

        if (gameExited && transaction is not null)
        {
            try { await transaction.RestoreAsync(force: true); }
            catch (Exception ex) { outcome = TestOutcome.Failure(ExitCodes.TaskFailed, "TRANSACTION_RESTORE_FAILED", ex.Message); }
        }
        if (verifyWorkshopAssets)
        {
            try { WorkshopAssetVerificationScope.RestorePending(context, assetTestTarget); }
            catch (Exception ex) { outcome = TestOutcome.Failure(ExitCodes.TaskFailed, "WORKSHOP_ASSET_RESTORE_FAILED", ex.Message); }
        }

        if (mode == "auto")
        {
            try { LogArchive.PruneAutoTestRuns(outputPath, context.Config.Retention.MaxAutoTestRuns); }
            catch (Exception ex) { outcome = TestOutcome.Failure(ExitCodes.TaskFailed, "AUTO_RESULT_RETENTION_FAILED", ex.Message); }
        }

        try
        {
            var keepCount = mode == "auto"
                ? Math.Min(context.Config.Retention.MaxLogFiles, context.Config.Retention.MaxAutoTestRuns)
                : context.Config.Retention.MaxLogFiles;
            if (mode is not ("groupcombat" or "arena")) LogArchive.PruneTestRunDirectories(TestArtifactPaths.LogRoot(context), keepCount);
        }
        catch (Exception ex)
        {
            outcome = TestOutcome.Failure(ExitCodes.TaskFailed, "TEST_LOG_RETENTION_FAILED", ex.Message);
        }

        if (!outcome.Ok)
            return CliResult.WriteFailure(command, outcome.ExitCode, outcome.Code, outcome.Message, context.Root, new
            {
                runId,
                mode,
                validation = scenarioValidation,
                artifacts = artifactPaths,
                logSummary,
                scopes = selection.Scopes,
                defNames = verbose ? selection.DefNames : null,
                batchSize,
                dependencyWarnings,
                isolatedDesktop = isolation.Enabled,
                isolatedDesktopSource = isolation.Source,
                activeModCount = modList.Mods.Count,
                gameStillRunning = !gameExited,
                gameProcessId = !gameExited ? gameProcessId : null,
                transactionRetained = !gameExited && transaction is not null,
                cleanupCommand = !gameExited ? "test cleanup（游戏退出后执行）" : null,
                mods = verbose ? modList.Mods : null,
                additions = verbose ? modList.Additions : null,
                outcome.Details
            }, runWarnings);

        return CliResult.WriteSuccess(command, context.Root, new
        {
            runId,
            mode,
            timeoutSeconds = timeout,
            skippedScenarioFiles = scenarioPlan?.Arena?.SkippedFiles,
            validation = scenarioValidation,
            artifacts = artifactPaths,
            logSummary,
            targetPackageId,
            scopes = selection.Scopes,
            defNames = verbose ? selection.DefNames : null,
            batchSize,
            captureScreenshots = mode is "auto" or "groupcombat" or "arena",
            isolatedDesktop = isolation.Enabled,
            isolatedDesktopSource = isolation.Source,
            activeModCount = modList.Mods.Count,
            gameStillRunning = !gameExited,
            gameProcessId = !gameExited ? gameProcessId : null,
            transactionRetained = !gameExited && transaction is not null,
            cleanupCommand = !gameExited ? "test cleanup（游戏退出后执行）" : null,
            additionCount = modList.Additions.Count,
            mods = verbose ? modList.Mods : null,
            additions = verbose ? modList.Additions : null,
            signal = outcome.Message,
            result = outcome.Details,
            recoveredTransaction = recovery.Found,
            workshopAssetsVerified = verifyWorkshopAssets
        }, runWarnings);
    }

    private static async Task<TestOutcome> WaitForModeAsync(
        string mode,
        Process game,
        int timeoutSeconds,
        string syncLogPath,
        long logOffset,
        string outputPath,
        string? packageId,
        string runId,
        IReadOnlyDictionary<string, AutoResultFingerprint> resultSnapshot,
        CancellationToken cancellationToken,
        bool verbose,
        ScenarioPlan? scenarioPlan = null)
    {
        var startedAt = DateTime.UtcNow;
        var deadline = startedAt.AddSeconds(timeoutSeconds);
        var heartbeatTimeout = HeartbeatTimeoutOverride ?? TimeSpan.FromSeconds(60);
        DateTime? lastHeartbeatAt = null;
        long observedHeartbeatSequence = 0;
        const string quickSignal = "[LogSyncMod] RUNTIME_READY_TO_CLOSE";
        var autoSignal = mode == "arena" ? $"[LogSyncArena] COMPLETED runId={runId}" : mode == "groupcombat" ? $"[LogSyncGroupCombat] COMPLETED runId={runId}" : $"[LogSyncAutoTest] COMPLETED runId={runId}";
        var scanner = new IncrementalTestLogScanner(runId, quickSignal, autoSignal);
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var read = await IncrementalLogReader.ReadAsync(syncLogPath, logOffset, cancellationToken);
            logOffset = read.Offset;
            if (read.Reset) scanner.ResetInput();
            scanner.Append(read.Text);

            var now = DateTime.UtcNow;
            if (scanner.LastHeartbeatSequence > observedHeartbeatSequence)
            {
                observedHeartbeatSequence = scanner.LastHeartbeatSequence;
                lastHeartbeatAt = now;
            }

            if (mode == "quick" && scanner.QuickReadyFollowedByHeartbeat)
                return TestOutcome.Success("quick ready signal followed by main-thread heartbeat");

            if (mode == "auto")
            {
                if (scanner.AutoCompleted || game.HasExited)
                {
                    var validation = AutoResultValidator.Validate(outputPath, packageId, runId, resultSnapshot, verbose);
                    if (validation.Ok) return TestOutcome.Success(scanner.AutoCompleted ? $"{mode} completed signal" : $"{mode} result after game exit", validation.Details);
                    if (scanner.AutoCompleted) return TestOutcome.Failure(ExitCodes.GameFailed, validation.Code, validation.Message, validation.Details);
                }
            }
            if (mode is "groupcombat" or "arena" && (scanner.AutoCompleted || game.HasExited))
            {
                var validation = mode == "arena" ? ArenaResultValidator.Validate(outputPath, runId, scenarioPlan?.Arena) : GroupCombatResultValidator.Validate(outputPath, runId, scenarioPlan);
                if (validation.Ok) return TestOutcome.Success(mode + " completed", validation.Details);
                if (scanner.AutoCompleted) return TestOutcome.Failure(ExitCodes.GameFailed, validation.Code, validation.Message, validation.Details);
            }

            if (game.HasExited)
            {
                if (mode == "manual") return TestOutcome.Success("manual game exit");
                return TestOutcome.Failure(ExitCodes.GameFailed, "GAME_EXITED_EARLY", "RimWorld 在收到测试完成信号前退出");
            }

            var silenceStartedAt = lastHeartbeatAt ?? startedAt;
            if (now - silenceStartedAt >= heartbeatTimeout)
            {
                var silence = now - silenceStartedAt;
                return TestOutcome.Failure(
                    ExitCodes.Timeout,
                    "GAME_HUNG",
                    lastHeartbeatAt.HasValue ? "RimWorld 主线程心跳中断超过 60 秒，判定游戏卡死" : "RimWorld 启动后 60 秒未产生主线程心跳，判定游戏卡死",
                    new
                    {
                        runId,
                        syncLogPath,
                        lastHeartbeatSequence = observedHeartbeatSequence,
                        heartbeatTimeoutSeconds = heartbeatTimeout.TotalSeconds,
                        heartbeatSilenceSeconds = silence.TotalSeconds
                    });
            }

            await Task.Delay(500, cancellationToken);
        }
        return TestOutcome.Failure(ExitCodes.Timeout, "TEST_TIMEOUT", $"{mode} 模式等待超时");
    }

    private static object? SummarizeLockInfo(string lockPath)
    {
        if (EnvironmentLock.ReadInfo(lockPath) is not JsonElement info || info.ValueKind != JsonValueKind.Object) return null;
        return new
        {
            pid = info.TryGetProperty("pid", out var pid) && pid.TryGetInt32(out var processId) ? processId : (int?)null,
            command = info.TryGetProperty("command", out var command) ? command.GetString() : null,
            projectPath = info.TryGetProperty("projectPath", out var projectPath) ? projectPath.GetString() : null
        };
    }

    private sealed record TestOutcome(bool Ok, int ExitCode, string Code, string Message, object? Details = null)
    {
        public static TestOutcome Success(string message, object? details = null) => new(true, ExitCodes.Success, "", message, details);
        public static TestOutcome Failure(int exitCode, string code, string message, object? details = null) => new(false, exitCode, code, message, details);
    }

    private sealed record TestLogSummary(
        int ErrorCount,
        int WarningCount,
        bool Available,
        bool CountComplete,
        bool Truncated,
        string? ReadError)
    {
        public string Source => "syncLog";

        public static TestLogSummary Read(string path, bool gameExited)
        {
            if (!File.Exists(path))
                return new TestLogSummary(0, 0, false, false, false, "本轮精选日志文件不存在");

            try
            {
                var errorCount = 0;
                var warningCount = 0;
                var truncated = false;
                foreach (var line in File.ReadLines(path))
                {
                    if (line.StartsWith("--- Log line limit reached", StringComparison.Ordinal))
                        truncated = true;

                    var levelStart = line.IndexOf("] [", StringComparison.Ordinal);
                    if (levelStart < 0) continue;
                    var levelAndTimestamp = line.Substring(levelStart + 3);
                    if (levelAndTimestamp.StartsWith("Error] [", StringComparison.OrdinalIgnoreCase))
                        errorCount++;
                    else if (levelAndTimestamp.StartsWith("Warning] [", StringComparison.OrdinalIgnoreCase))
                        warningCount++;
                }

                return new TestLogSummary(errorCount, warningCount, true, gameExited && !truncated, truncated, null);
            }
            catch (Exception ex)
            {
                return new TestLogSummary(0, 0, false, false, false, ex.Message);
            }
        }
    }
}

public sealed record AutoTestSelection(IReadOnlyList<string> Scopes, IReadOnlyList<string> DefNames, bool HasExplicitScopes);

public static class AutoTestSelectionParser
{
    private static readonly IReadOnlyDictionary<string, string> ScopeNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["standard"] = "Standard",
        ["ui"] = "UI",
        ["combat"] = "Combat",
        ["view"] = "View",
        ["misc"] = "Misc",
        ["content"] = "Content",
        ["recipes"] = "Recipes",
        ["hediffs"] = "Hediffs",
        ["turrets"] = "Turrets",
        ["rangedweapons"] = "RangedWeapons",
        ["meleeweapons"] = "MeleeWeapons",
        ["threeviews"] = "ThreeViews",
        ["combatpawns"] = "CombatPawns",
        ["skillpocketmaps"] = "SkillPocketMaps"
    };

    public static bool TryParse(string[] args, string mode, out AutoTestSelection selection, out string? error)
    {
        selection = new AutoTestSelection(["Standard"], [], false);
        error = null;

        var nativeScopes = CliArgs.Values(args, "--scope");
        if (nativeScopes.Count > 0 && mode != "auto")
            return Fail("--scope 仅适用于 --mode auto。示例：RimDevTools.exe test run --mode auto --scope turrets", out error);

        var rawScopes = nativeScopes;
        var scopes = new List<string>();
        var seenScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawScopes)
        {
            var value = raw.Trim();
            if (value.Length == 0 || !ScopeNames.TryGetValue(value, out var normalized))
                return Fail($"未知测试范围: {raw}", out error);
            if (seenScopes.Add(normalized)) scopes.Add(normalized);
        }
        if (scopes.Count == 0) scopes.Add("Standard");

        var nativeDefNames = CliArgs.Values(args, "--defname");
        if (nativeDefNames.Count > 0 && mode != "auto")
            return Fail("--defname 仅适用于 --mode auto。示例：RimDevTools.exe test run --mode auto --defname MyMod_Weapon", out error);

        var defNames = new List<string>();
        var seenDefNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in nativeDefNames)
        {
            var value = raw.Trim();
            if (value.Length == 0) return Fail("--defname 不能为空", out error);
            if (seenDefNames.Add(value)) defNames.Add(value);
        }

        selection = new AutoTestSelection(scopes, defNames, rawScopes.Count > 0);
        return true;
    }

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }
}

public sealed record ModListAddition(string PackageId, int Index, string Reason);
public sealed record ModListResolution(IReadOnlyList<string> Mods, IReadOnlyList<ModListAddition> Additions, IReadOnlyList<ModDependencyWarning> DependencyWarnings);

public static class ModListParser
{
    internal static readonly string[] RequiredStartupMods =
    [
        "brrainz.harmony",
        "brrainz.cameraplus",
        "trigger.logsyncmod"
    ];

    public static ModListResolution? Resolve(ProjectContext context, string? path, out CliError? error)
        => ResolveCore(context, path, "trigger.logsyncmod", "logsync_tooling", context.Config.CurrentPackageId(context.Root), "current_project", out error);

    public static ModListResolution? Resolve(ProjectContext context, string? path, string? targetPackageId, out CliError? error)
        => ResolveCore(context, path, "trigger.logsyncmod", "logsync_tooling", targetPackageId, "target_mod", out error);

    private static ModListResolution? ResolveCore(ProjectContext context, string? path, string toolingPackageId, string toolingReason, string? targetPackageId, string targetReason, out CliError? error)
    {
        error = null;
        List<string> mods;
        if (path is null)
        {
            mods = context.Config.MinActiveMods
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        else
        {
            if (!File.Exists(path))
            {
                error = new CliError("MODS_FILE_NOT_FOUND", $"ModList 文件不存在: {path}");
                return null;
            }
            try
            {
                var document = XDocument.Load(path);
                var active = document.Root?.Elements().FirstOrDefault(x => x.Name.LocalName.Equals("activeMods", StringComparison.OrdinalIgnoreCase));
                if (active is null)
                {
                    error = new CliError("ACTIVE_MODS_MISSING", "ModList XML 缺少 activeMods");
                    return null;
                }
                mods = active.Elements()
                    .Where(x => x.Name.LocalName.Equals("li", StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Value.Trim())
                    .Where(x => x.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                error = new CliError("MODS_XML_INVALID", ex.Message);
                return null;
            }
        }

        var requiredMods = context.Config.MinActiveMods
            .Where(packageId => !string.IsNullOrWhiteSpace(packageId))
            .Concat(RequiredStartupMods)
            .Append(toolingPackageId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var disabledRequiredMods = requiredMods
            .Where(required => !mods.Contains(required, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        if (disabledRequiredMods.Length > 0)
        {
            error = new CliError(
                "REQUIRED_MODS_DISABLED",
                "测试启动被拒绝：以下 min_active_mods 或启动必须模组未出现在本次 ModList 的 <activeMods> 中。请将它们加入 mod_config.jsonc 的 min_active_mods，或加入 --active-mods-file 指定文件的 <activeMods> 后重试；这不是模组文件缺失错误。",
                new
                {
                    required = requiredMods,
                    missingFromActiveMods = disabledRequiredMods,
                    activationConfig = "min_active_mods",
                    activationModsFileElement = "activeMods"
                });
            return null;
        }

        var additions = new List<ModListAddition>();
        if (!mods.Contains("ludeon.rimworld", StringComparer.OrdinalIgnoreCase))
        {
            var harmonyIndex = mods.FindIndex(mod => mod.Equals("brrainz.harmony", StringComparison.OrdinalIgnoreCase));
            var coreIndex = harmonyIndex >= 0 ? harmonyIndex + 1 : 0;
            mods.Insert(coreIndex, "ludeon.rimworld");
            additions.Add(new ModListAddition("ludeon.rimworld", coreIndex, "rimworld_core"));
        }
        NormalizeDefaultModOrder(mods, context.Config.MinActiveMods);
        AddBeforeTooling(mods, targetPackageId, toolingPackageId, targetReason, additions);
        AddBeforeTooling(mods, toolingPackageId, toolingPackageId, toolingReason, additions);

        var missing = mods.Where(x => !IsResolvable(context, x)).ToArray();
        if (missing.Length > 0)
        {
            error = new CliError("MOD_NOT_RESOLVED", "以下模组无法在游戏 Mods 或 Workshop 中解析", new { missing });
            return null;
        }
        var dependencyWarnings = ModDependencyInspector.Inspect(context, mods);
        return new ModListResolution(mods, additions, dependencyWarnings);
    }

    public static List<string>? Load(ProjectContext context, string? path, out CliError? error)
        => Resolve(context, path, out error)?.Mods.ToList();

    public static void UpdateGameVersion(string path, string gameVersion)
    {
        var document = XDocument.Load(path);
        var root = document.Root ?? throw new InvalidDataException("ModsConfig.xml 缺少根节点");
        if (root.Element("version")?.Value == gameVersion) return;
        root.SetElementValue("version", gameVersion);
        var content = document.Declaration is null ? document.ToString() : $"{document.Declaration}{Environment.NewLine}{document}";
        AtomicFile.WriteAllText(path, content);
    }

    public static string Render(string path, IReadOnlyList<string> mods)
    {
        var document = File.Exists(path) ? XDocument.Load(path) : new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement("ModsConfigData"));
        var root = document.Root ?? throw new InvalidDataException("ModsConfig.xml 缺少根节点");
        var active = root.Elements().FirstOrDefault(x => x.Name.LocalName.Equals("activeMods", StringComparison.OrdinalIgnoreCase)) ?? new XElement("activeMods");
        if (active.Parent is null) root.Add(active);
        active.RemoveNodes();
        foreach (var mod in mods) active.Add(new XElement("li", mod));
        return document.Declaration is null ? document.ToString() : $"{document.Declaration}{Environment.NewLine}{document}";
    }

    public static Task WriteAsync(string path, IReadOnlyList<string> mods)
    {
        AtomicFile.WriteAllText(path, Render(path, mods));
        return Task.CompletedTask;
    }

    private static void AddBeforeTooling(List<string> mods, string? packageId, string toolingPackageId, string reason, List<ModListAddition> additions)
    {
        if (string.IsNullOrWhiteSpace(packageId) || mods.Contains(packageId, StringComparer.OrdinalIgnoreCase)) return;
        var index = mods.FindIndex(x => x.Equals(toolingPackageId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) index = mods.Count;
        mods.Insert(index, packageId);
        additions.Add(new ModListAddition(packageId, index, reason));
    }

    private static void NormalizeDefaultModOrder(List<string> mods, IReadOnlyList<string> defaultOrder)
    {
        var orderedDefaults = defaultOrder
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (orderedDefaults.Count == 0) return;

        var rank = orderedDefaults
            .Select((packageId, index) => new { packageId, index })
            .ToDictionary(x => x.packageId, x => x.index, StringComparer.OrdinalIgnoreCase);
        var defaultIndices = mods
            .Select((packageId, index) => new { packageId, index })
            .Where(x => rank.ContainsKey(x.packageId))
            .Select(x => x.index)
            .ToArray();
        var sortedDefaults = defaultIndices
            .Select(index => mods[index])
            .OrderBy(packageId => rank[packageId])
            .ToArray();

        for (var i = 0; i < defaultIndices.Length; i++) mods[defaultIndices[i]] = sortedDefaults[i];
    }

    private static bool IsResolvable(ProjectContext context, string packageId)
    {
        if (packageId.Equals(context.Config.CurrentPackageId(context.Root), StringComparison.OrdinalIgnoreCase)) return true;
        if (packageId.StartsWith("ludeon.rimworld", StringComparison.OrdinalIgnoreCase)) return true;

        var roots = new[] { Path.Combine(context.Config.RimWorldDir ?? "", "Mods") }
            .Concat(context.Config.WorkshopPaths)
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            foreach (var modDirectory in Directory.EnumerateDirectories(root))
            {
                var about = Path.Combine(modDirectory, "About", "About.xml");
                if (!File.Exists(about)) continue;
                try
                {
                    var candidate = XDocument.Load(about).Root?.Elements().FirstOrDefault(x => x.Name.LocalName.Equals("packageId", StringComparison.OrdinalIgnoreCase))?.Value.Trim();
                    if (candidate?.Equals(packageId, StringComparison.OrdinalIgnoreCase) == true) return true;
                }
                catch { }
            }
        }
        return false;
    }
}

public sealed record TestArtifactPaths(string DirectoryPath, string SyncLogPath, string AutoTestOutputPath)
{
    public static string LogRoot(ProjectContext context) => Path.Combine(context.Root, ".tools", "log");

    public static TestArtifactPaths Create(ProjectContext context, string kind = "auto")
    {
        var paths = LogSyncMod.AutoTest.TestArtifactDirectory.Allocate(context.Root, kind);
        return new TestArtifactPaths(paths.DirectoryPath, paths.SyncLogPath, paths.AutoTestOutputPath);
    }
}

public static class SettingsEditor
{
    public static string SyncLogPath(ProjectContext context) => Path.Combine(TestArtifactPaths.LogRoot(context), "精选日志.log");
    public static string AutoTestOutputPath(ProjectContext context) => Path.Combine(TestArtifactPaths.LogRoot(context), "AutoTestOutput");

    public static async Task<bool> UpdateAsync(ProjectContext context, string mode, ConfigTransaction? transaction = null, string? runId = null, string? targetPackageId = null, bool? muteAudio = null, IReadOnlyList<string>? scopes = null, bool hasExplicitScopes = false, IReadOnlyList<string>? defNames = null, int? batchSize = null, TestArtifactPaths? artifacts = null, ScenarioPlan? scenarioPlan = null)
    {
        var path = GameEnvironment.LogSyncSettingsPath(context) ?? throw new InvalidOperationException("mods_config_path 未配置或无效");
        var document = File.Exists(path)
            ? XDocument.Load(path)
            : new XDocument(
                new XDeclaration("1.0", "utf-8", null),
                new XElement("SettingsBlock", new XElement("ModSettings", new XAttribute("Class", "LogSyncMod.LogSyncSettings"))));
        var settings = document.Root?.DescendantsAndSelf().FirstOrDefault(x => x.Name.LocalName.Equals("ModSettings", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("LogSync 设置缺少 ModSettings 节点");
        var changed = false;
        var effectiveArtifacts = artifacts;
        changed |= Set(settings, "logPath", effectiveArtifacts?.SyncLogPath ?? SyncLogPath(context));
        changed |= SetList(settings, "keywords", context.Config.LogKeywords);
        if (mode is "quick" or "auto" or "groupcombat" or "arena")
        {
            changed |= Set(settings, "syncWarning", "True");
            changed |= Set(settings, "syncError", "True");
        }

        var auto = mode == "auto";
        changed |= Set(settings, "autoTestEnabled", auto ? "True" : "False");
        changed |= Set(settings, "autoTestTargetPackageId", auto ? targetPackageId?.ToLowerInvariant() ?? context.Config.CurrentPackageId(context.Root)?.ToLowerInvariant() ?? "" : "");
        changed |= Set(settings, "autoTestRunId", runId ?? "");
        // Scribe interprets string escape sequences; an opaque base64 envelope preserves XML/JSON bytes.
        changed |= Set(settings, "autoTestScenarioPlan", scenarioPlan is null || mode != "auto" ? "" : Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(scenarioPlan))));
        changed |= Set(settings, "groupCombatPlan", scenarioPlan is null || mode != "groupcombat" ? "" : Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(scenarioPlan))));
        changed |= Set(settings, "arenaPlan", mode == "arena" && scenarioPlan?.Arena != null ? Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(scenarioPlan.Arena))) : "");
        changed |= Set(settings, "autoTestProjectRoot", mode is "manual" or "auto" or "groupcombat" or "arena" ? Path.GetFullPath(context.Root) : "");
        changed |= Set(settings, "autoTestOutputPath", effectiveArtifacts?.AutoTestOutputPath ?? AutoTestOutputPath(context));
        var effectiveScopes = scopes is { Count: > 0 } ? DistinctValues(scopes) : ["Standard"];
        var effectiveDefNames = defNames is { Count: > 0 } ? DistinctValues(defNames) : [];
        changed |= Set(settings, "autoTestScope", hasExplicitScopes ? effectiveScopes[0] : "Standard");
        changed |= hasExplicitScopes
            ? SetList(settings, "autoTestScopes", effectiveScopes)
            : Remove(settings, "autoTestScopes");
        changed |= effectiveDefNames.Count > 0
            ? SetList(settings, "autoTestTargetDefNames", effectiveDefNames)
            : Remove(settings, "autoTestTargetDefNames");
        if (auto && batchSize.HasValue) changed |= Set(settings, "autoTestBatchSize", Math.Max(1, batchSize.Value).ToString());
        changed |= Set(settings, "autoTestCaptureScreenshots", "True");
        changed |= Set(settings, "autoTestPreventPause", mode is "groupcombat" or "arena" ? "False" : "True");
        changed |= Set(settings, "autoTestUseFastSpeed", mode is "groupcombat" or "arena" ? "False" : "True");
        changed |= Set(settings, "testMuteAudio", muteAudio == true ? "True" : "False");
        changed |= Set(settings, "testSessionActive", string.IsNullOrWhiteSpace(runId) ? "False" : "True");
        changed |= Set(settings, "testSessionKind", string.IsNullOrWhiteSpace(runId) ? "" : mode);

        if (!changed) return false;
        var content = document.ToString(SaveOptions.None);
        if (transaction is null) AtomicFile.WriteAllText(path, content);
        else await transaction.WriteAllTextAsync(path, content);
        return true;
    }

    private static bool Set(XElement parent, string name, string value)
    {
        var node = parent.Elements().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (node is null)
        {
            parent.Add(new XElement(name, value));
            return true;
        }
        if (node.Value == value) return false;
        node.Value = value;
        return true;
    }

    private static bool SetList(XElement parent, string name, IEnumerable<string> values)
    {
        var normalized = values.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToArray();
        var node = parent.Elements().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
        var current = node?.Elements().Where(x => x.Name.LocalName.Equals("li", StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).ToArray() ?? [];
        if (current.SequenceEqual(normalized, StringComparer.Ordinal)) return false;
        node ??= new XElement(name);
        if (node.Parent is null) parent.Add(node);
        node.RemoveNodes();
        foreach (var value in normalized) node.Add(new XElement("li", value));
        return true;
    }

    private static bool Remove(XElement parent, string name)
    {
        var nodes = parent.Elements().Where(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (nodes.Length == 0) return false;
        foreach (var node in nodes) node.Remove();
        return true;
    }

    private static IReadOnlyList<string> DistinctValues(IEnumerable<string> values)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            var normalized = value?.Trim();
            if (!string.IsNullOrEmpty(normalized) && seen.Add(normalized)) result.Add(normalized);
        }
        return result;
    }
}

public sealed record AutoResultFingerprint(long Length, long LastWriteTicks);
public sealed record AutoResultValidation(bool Ok, string Code, string Message, object? Details = null);

public static class AutoResultValidator
{
    public static IReadOnlyDictionary<string, AutoResultFingerprint> Snapshot(string outputPath)
        => !Directory.Exists(outputPath)
            ? new Dictionary<string, AutoResultFingerprint>(StringComparer.OrdinalIgnoreCase)
            : Directory.EnumerateFiles(outputPath, "*_Result.json", SearchOption.TopDirectoryOnly)
                .ToDictionary(Path.GetFullPath, Fingerprint, StringComparer.OrdinalIgnoreCase);

    public static AutoResultValidation Validate(string outputPath, string? expectedPackageId, string expectedRunId, IReadOnlyDictionary<string, AutoResultFingerprint> snapshot, bool verbose = false)
    {
        if (!Directory.Exists(outputPath)) return Failure("AUTO_RESULT_MISSING", "未找到自动测试输出目录");
        var candidates = Directory.EnumerateFiles(outputPath, "*_Result.json", SearchOption.TopDirectoryOnly)
            .Where(path => !snapshot.TryGetValue(Path.GetFullPath(path), out var old) || old != Fingerprint(path))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
        if (candidates.Length == 0) return Failure("AUTO_RESULT_MISSING", "未找到本轮自动测试结果 JSON");

        foreach (var path in candidates)
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                var packageId = root.TryGetProperty("packageId", out var packageNode) ? packageNode.GetString() : null;
                if (!string.Equals(packageId, expectedPackageId, StringComparison.OrdinalIgnoreCase)) continue;
                var runId = root.TryGetProperty("runId", out var runIdNode) ? runIdNode.GetString() : null;
                if (!string.Equals(runId, expectedRunId, StringComparison.Ordinal)) continue;
                if (root.TryGetProperty("evidencePath", out var evidencePathNode))
                {
                    var evidencePathValue = evidencePathNode.GetString();
                    if (string.IsNullOrWhiteSpace(evidencePathValue))
                        return Failure("AUTO_EVIDENCE_MISSING", "结果声明了空的 Evidence 路径", new { path });
                    var evidencePath = Path.IsPathRooted(evidencePathValue)
                        ? evidencePathValue
                        : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, evidencePathValue));
                    if (!File.Exists(evidencePath))
                        return Failure("AUTO_EVIDENCE_MISSING", "未找到结构化 Evidence 文件", new { path, evidencePath });
                    try
                    {
                        using var evidenceDocument = JsonDocument.Parse(File.ReadAllText(evidencePath));
                        var evidenceRoot = evidenceDocument.RootElement;
                        if (!evidenceRoot.TryGetProperty("schemaVersion", out var schemaNode) || !schemaNode.TryGetInt32(out var schemaVersion) || schemaVersion != 1)
                            return Failure("AUTO_EVIDENCE_INVALID", "Evidence schemaVersion 不受支持", new { path, evidencePath });
                        var evidenceRunId = evidenceRoot.TryGetProperty("runId", out var evidenceRunNode) ? evidenceRunNode.GetString() : null;
                        var evidencePackageId = evidenceRoot.TryGetProperty("packageId", out var evidencePackageNode) ? evidencePackageNode.GetString() : null;
                        if (!string.Equals(evidenceRunId, runId, StringComparison.Ordinal) || !string.Equals(evidencePackageId, packageId, StringComparison.OrdinalIgnoreCase))
                            return Failure("AUTO_EVIDENCE_MISMATCH", "Evidence 与 Result 的 runId/packageId 不匹配", new { path, evidencePath, runId, evidenceRunId, packageId, evidencePackageId });
                        if (!evidenceRoot.TryGetProperty("success", out var evidenceSuccessNode) ||
                            (evidenceSuccessNode.ValueKind != JsonValueKind.True && evidenceSuccessNode.ValueKind != JsonValueKind.False))
                            return Failure("AUTO_EVIDENCE_INVALID", "Evidence 缺少有效的 success 状态", new { path, evidencePath });
                        if (!evidenceSuccessNode.GetBoolean())
                            return Failure("AUTO_EVIDENCE_FAILED", "Evidence 报告本轮自动测试失败", new {
                                path, evidencePath,
                                scenarioFailures = ReadScenarioFailures(root, verbose, out var scenarioFailuresTruncated),
                                scenarioFailuresTruncated
                            });
                    }
                    catch (JsonException ex)
                    {
                        return Failure("AUTO_EVIDENCE_INVALID", "Evidence JSON 无法解析: " + ex.Message, new { path, evidencePath });
                    }
                    catch (IOException ex)
                    {
                        return Failure("AUTO_EVIDENCE_INVALID", "无法读取 Evidence: " + ex.Message, new { path, evidencePath });
                    }
                }
                if (!root.TryGetProperty("completeness", out var completeness) || completeness.GetString() != "Complete")
                    return Failure("AUTO_RESULT_INCOMPLETE", "自动测试结果不完整", new { path });
                if (!ReadInt(root, "manifestMissing", out var missing) || missing != 0)
                    return Failure("AUTO_RESULT_INCOMPLETE", "自动测试存在缺失用例", new { path, missing });
                var hasExecuted = ReadInt(root, "manifestExecuted", out var executed);
                var hasPlanned = ReadInt(root, "manifestPlanned", out var planned);
                if (!hasExecuted || !hasPlanned || executed < planned)
                    return Failure("AUTO_RESULT_INCOMPLETE", "自动测试未执行全部计划用例", new { path, executed, planned });
                if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                    return Failure("AUTO_RESULT_INVALID", "自动测试结果缺少 results", new { path });
                var scenarioError = ScenarioResultValidator.Validate(root);
                if (scenarioError is not null) return Failure("AUTO_SCENARIO_RESULT_INVALID", scenarioError, new { path });

                var failed = results.EnumerateArray()
                    .Where(item =>
                        !item.TryGetProperty("status", out var status) ||
                        !AutoTestResultStatus.IsSuccess(status.GetString() ?? string.Empty))
                    .Select(item => item.TryGetProperty("caseId", out var caseId) ? caseId.GetString() : null)
                    .ToArray();
                if (failed.Length > 0)
                {
                    const int failurePreviewLimit = 20;
                    return Failure("AUTO_RESULT_FAILED", "自动测试结果包含失败用例", new
                    {
                        path,
                        failedCount = failed.Length,
                        truncated = !verbose && failed.Length > failurePreviewLimit,
                        failed = verbose ? failed : failed.Take(failurePreviewLimit).ToArray(),
                        scenarioFailures = ReadScenarioFailures(root, verbose, out var scenarioFailuresTruncated),
                        scenarioFailuresTruncated
                    });
                }
                return new AutoResultValidation(true, "", "", new { path, packageId, runId, executed, planned });
            }
            catch (JsonException ex)
            {
                return Failure("AUTO_RESULT_INVALID", $"自动测试结果 JSON 无法解析: {ex.Message}", new { path });
            }
            catch (IOException ex)
            {
                return Failure("AUTO_RESULT_INVALID", $"无法读取自动测试结果: {ex.Message}", new { path });
            }
        }
        return Failure("AUTO_RESULT_MISMATCH", "本轮结果不属于当前项目或 runId 不匹配", new { expectedPackageId, expectedRunId });
    }

    private sealed record ScenarioFailurePreview(string? CaseId, string? TestDefName, IReadOnlyList<ScenarioFailureDiagnostic> Diagnostics);

    private static IReadOnlyList<ScenarioFailurePreview> ReadScenarioFailures(JsonElement root, bool verbose, out bool truncated)
    {
        truncated = false;
        var failures = new List<ScenarioFailurePreview>();
        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return failures;
        foreach (var item in results.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("scenario", out var scenario) || scenario.ValueKind != JsonValueKind.Object) continue;
            if (!scenario.TryGetProperty("Diagnostics", out var diagnostics) && !scenario.TryGetProperty("diagnostics", out diagnostics)) continue;
            if (diagnostics.ValueKind != JsonValueKind.Array || diagnostics.GetArrayLength() == 0) continue;
            if (!verbose && failures.Count >= 20) { truncated = true; break; }
            var entries = JsonSerializer.Deserialize<List<ScenarioFailureDiagnostic>>(diagnostics.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            var caseId = item.TryGetProperty("caseId", out var id) ? id.GetString() : null;
            var testName = scenario.TryGetProperty("TestDefName", out var name) || scenario.TryGetProperty("testDefName", out name) ? name.GetString() : null;
            failures.Add(new(caseId, testName, entries));
        }
        return failures;
    }

    private static AutoResultFingerprint Fingerprint(string path)
    {
        var info = new FileInfo(path);
        return new AutoResultFingerprint(info.Length, info.LastWriteTimeUtc.Ticks);
    }

    private static bool ReadInt(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var node) && node.TryGetInt32(out value);
    }

    private static AutoResultValidation Failure(string code, string message, object? details = null) => new(false, code, message, details);
}

public static class LogArchive
{
    public static void PruneTestRunDirectories(string logRoot, int keepCount)
    {
        if (!Directory.Exists(logRoot)) return;
        var directories = Directory.EnumerateDirectories(logRoot)
            .Where(path => Regex.IsMatch(Path.GetFileName(path), @"^\[\d{4}-\d{2}, \d{2}-\d{2}\](?:_\d{2})?$", RegexOptions.CultureInvariant))
            .Where(path => !LogSyncMod.AutoTest.TestArtifactDirectory.IsIndependent(path))
            .OrderByDescending(Directory.GetLastWriteTimeUtc)
            .ToArray();
        foreach (var obsolete in directories.Skip(Math.Max(1, keepCount)))
            Directory.Delete(obsolete, true);
    }

    public static void Rotate(string logPath, int keepCount)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        if (File.Exists(logPath) && new FileInfo(logPath).Length > 0)
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var archive = Path.Combine(Path.GetDirectoryName(logPath)!, $"{Path.GetFileNameWithoutExtension(logPath)}_{stamp}{Path.GetExtension(logPath)}");
            var index = 1;
            while (File.Exists(archive)) archive = Path.Combine(Path.GetDirectoryName(logPath)!, $"{Path.GetFileNameWithoutExtension(logPath)}_{stamp}_{index++}{Path.GetExtension(logPath)}");
            File.Move(logPath, archive);
        }
        AtomicFile.WriteAllText(logPath, "");

        var managed = Directory.EnumerateFiles(Path.GetDirectoryName(logPath)!, $"{Path.GetFileNameWithoutExtension(logPath)}_*{Path.GetExtension(logPath)}")
            .Append(logPath)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
        foreach (var obsolete in managed.Skip(Math.Max(1, keepCount))) File.Delete(obsolete);
    }

    public static void PruneAutoTestRuns(string outputPath, int keepCount)
    {
        if (!Directory.Exists(outputPath)) return;
        var suffixes = new[] { "_Result.json", "_Report.md", "_Manifest.json", "_Evidence.json", "_Screenshots" };
        var groups = Directory.EnumerateFileSystemEntries(outputPath)
            .Select(path => new { Path = path, Key = suffixes.FirstOrDefault(suffix => Path.GetFileName(path).EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) is { } suffix ? Path.GetFileName(path)[..^suffix.Length] : null })
            .Where(x => x.Key is not null)
            .GroupBy(x => x.Key!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Max(item => File.GetLastWriteTimeUtc(item.Path)))
            .Skip(Math.Max(0, keepCount));
        foreach (var group in groups)
        {
            foreach (var entry in group)
            {
                if (Directory.Exists(entry.Path)) Directory.Delete(entry.Path, true);
                else File.Delete(entry.Path);
            }
        }
    }
}
