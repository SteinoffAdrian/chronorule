using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using MediaColor = System.Windows.Media.Color;

namespace ChronoRule.App.ViewModels;

public enum FlowNodeKind
{
    Trigger = 0,
    ConditionGate = 1,
    Action = 2,
    IfElse = 3,
    LoopUntil = 4,
    WaitForCondition = 5,
    Parallel = 6,
    ParallelJoin = 7,
    Finally = 8
}

public sealed class FlowNodeItem : ObservableObject
{
    private double _x;
    private double _y;
    private bool _isSelected;
    private bool _isPlaybackActive;
    private bool _isPlaybackVisited;
    private string _playbackBadge = string.Empty;
    private string _accentHex = "#6366F1";

    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public FlowNodeKind Kind { get; init; }
    public FlowStep? StepRef { get; init; }
    public List<FlowStep>? OwnerList { get; init; }
    public string BranchTag { get; init; } = "Main";
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string KindBadge { get; init; } = string.Empty;
    public bool HasManualOffset { get; set; }

    public double Width { get; init; } = 220;
    public double Height { get; init; } = 74;

    public double X
    {
        get => _x;
        set => SetProperty(ref _x, value);
    }

    public double Y
    {
        get => _y;
        set => SetProperty(ref _y, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsPlaybackActive
    {
        get => _isPlaybackActive;
        set => SetProperty(ref _isPlaybackActive, value);
    }

    public bool IsPlaybackVisited
    {
        get => _isPlaybackVisited;
        set => SetProperty(ref _isPlaybackVisited, value);
    }

    public string PlaybackBadge
    {
        get => _playbackBadge;
        set
        {
            if (SetProperty(ref _playbackBadge, value))
            {
                OnPropertyChanged(nameof(HasPlaybackBadge));
            }
        }
    }

    public bool HasPlaybackBadge => !string.IsNullOrWhiteSpace(PlaybackBadge);

    public string AccentHex
    {
        get => _accentHex;
        set => SetProperty(ref _accentHex, value);
    }

    public bool CanDropChild => Kind is FlowNodeKind.IfElse or FlowNodeKind.LoopUntil or FlowNodeKind.Parallel;
    public bool IsStepNode => StepRef is not null;
}

public sealed class FlowEdgeItem : ObservableObject
{
    private string _pathData = string.Empty;
    private double _labelX;
    private double _labelY;
    private bool _isHighlighted;

    public string FromNodeId { get; init; } = string.Empty;
    public string ToNodeId { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public bool HasLabel => !string.IsNullOrWhiteSpace(Label);
    public string StrokeHex { get; init; } = "#64748B";

    public string PathData
    {
        get => _pathData;
        set => SetProperty(ref _pathData, value);
    }

    public double LabelX
    {
        get => _labelX;
        set => SetProperty(ref _labelX, value);
    }

    public double LabelY
    {
        get => _labelY;
        set => SetProperty(ref _labelY, value);
    }

    public bool IsHighlighted
    {
        get => _isHighlighted;
        set => SetProperty(ref _isHighlighted, value);
    }
}

public sealed class FlowPaletteBlock
{
    public string BlockKey { get; init; } = string.Empty;
    public FlowStepType StepType { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Hint { get; init; } = string.Empty;
    public string AccentHex { get; init; } = "#6366F1";
}

public sealed class VisualFlowDesignerViewModel : ObservableObject
{
    private readonly Action _notifyStructureChanged;
    private readonly Func<AutomationRule> _buildRuleSnapshot;
    private readonly Func<ActionConfig?> _buildCurrentActionTemplate;
    private readonly Func<IReadOnlyList<ConditionConfig>> _getStagedOrRuleConditions;
    private readonly IRuleDiagnosticsService? _diagnosticsService;
    private readonly IReadOnlyList<AutomationRule> _existingRules;

    private readonly Dictionary<string, Point> _manualOffsets = new(StringComparer.Ordinal);
    private FlowNodeItem? _selectedNode;
    private double _zoomLevel = 1.0;
    private double _panX = 28;
    private double _panY = 24;
    private double _canvasWidth = 1280;
    private double _canvasHeight = 820;
    private double _viewportWidth = 760;
    private double _viewportHeight = 460;

    // Interactive step-by-step playback
    private bool _isPlaybackMode;
    private FlowNodeItem? _playbackCursorNode;
    private readonly Stack<FlowNodeItem> _playbackResumeStack = new();
    private readonly HashSet<string> _visitedNodeIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _playbackVariables = new(StringComparer.OrdinalIgnoreCase);
    private int _playbackStepNumber;
    private string _playbackPromptText = string.Empty;
    private bool _playbackAwaitingBranchDecision;
    private bool _playbackCompleted;

    private TriggerConfig _currentTrigger = new();
    private List<ConditionConfig> _currentRootConditions = new();
    private ConditionMatchMode _currentConditionMode = ConditionMatchMode.All;
    private List<FlowStep> _rootSteps = new();
    private List<ActionConfig> _finallyActions = new();

    public const double MinimapWidth = 176;
    public const double MinimapHeight = 112;

    public ObservableCollection<FlowNodeItem> Nodes { get; } = new();
    public ObservableCollection<FlowEdgeItem> Edges { get; } = new();
    public ObservableCollection<FlowPaletteBlock> PaletteBlocks { get; } = new();
    public ObservableCollection<RuleDiagnosticIssue> LiveDiagnostics { get; } = new();
    public ObservableCollection<string> PlaybackTraceLines { get; } = new();

    public FlowNodeItem? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_selectedNode is not null) _selectedNode.IsSelected = false;
            if (SetProperty(ref _selectedNode, value))
            {
                if (_selectedNode is not null) _selectedNode.IsSelected = true;
                OnPropertyChanged(nameof(HasSelectedStepNode));
                OnPropertyChanged(nameof(CanAddThenChild));
                OnPropertyChanged(nameof(CanAddElseChild));
                OnPropertyChanged(nameof(CanAddParallelChild));
                OnPropertyChanged(nameof(SelectedNodeSummary));
            }
        }
    }

    public bool HasSelectedStepNode => SelectedNode?.StepRef is not null;
    public bool CanAddThenChild => SelectedNode?.Kind is FlowNodeKind.IfElse or FlowNodeKind.LoopUntil;
    public bool CanAddElseChild => SelectedNode?.Kind == FlowNodeKind.IfElse;
    public bool CanAddParallelChild => SelectedNode?.Kind == FlowNodeKind.Parallel;
    public string SelectedNodeSummary => SelectedNode is null
        ? LocalizationManager.Get("FlowDes_NoSelection")
        : $"{SelectedNode.KindBadge} · {SelectedNode.Title}";

    public double ZoomLevel
    {
        get => _zoomLevel;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.45, 1.65);
            if (SetProperty(ref _zoomLevel, clamped))
            {
                OnPropertyChanged(nameof(ZoomPercentText));
                UpdateMinimapViewport();
            }
        }
    }

    public string ZoomPercentText => $"{Math.Round(ZoomLevel * 100)}%";

    public double PanX
    {
        get => _panX;
        set
        {
            if (SetProperty(ref _panX, value))
            {
                UpdateMinimapViewport();
            }
        }
    }

    public double PanY
    {
        get => _panY;
        set
        {
            if (SetProperty(ref _panY, value))
            {
                UpdateMinimapViewport();
            }
        }
    }

    public double CanvasWidth
    {
        get => _canvasWidth;
        private set
        {
            if (SetProperty(ref _canvasWidth, value))
            {
                OnPropertyChanged(nameof(MinimapScale));
                UpdateMinimapViewport();
            }
        }
    }

    public double CanvasHeight
    {
        get => _canvasHeight;
        private set
        {
            if (SetProperty(ref _canvasHeight, value))
            {
                OnPropertyChanged(nameof(MinimapScale));
                UpdateMinimapViewport();
            }
        }
    }

    public double MinimapScale
    {
        get
        {
            double sx = MinimapWidth / Math.Max(400, CanvasWidth);
            double sy = MinimapHeight / Math.Max(300, CanvasHeight);
            return Math.Min(sx, sy);
        }
    }

    private double _minimapViewX;
    private double _minimapViewY;
    private double _minimapViewW = 80;
    private double _minimapViewH = 50;

    public double MinimapViewX { get => _minimapViewX; private set => SetProperty(ref _minimapViewX, value); }
    public double MinimapViewY { get => _minimapViewY; private set => SetProperty(ref _minimapViewY, value); }
    public double MinimapViewW { get => _minimapViewW; private set => SetProperty(ref _minimapViewW, value); }
    public double MinimapViewH { get => _minimapViewH; private set => SetProperty(ref _minimapViewH, value); }

    public bool IsPlaybackMode
    {
        get => _isPlaybackMode;
        private set => SetProperty(ref _isPlaybackMode, value);
    }

    public bool PlaybackAwaitingBranchDecision
    {
        get => _playbackAwaitingBranchDecision;
        private set => SetProperty(ref _playbackAwaitingBranchDecision, value);
    }

    public bool PlaybackCompleted
    {
        get => _playbackCompleted;
        private set => SetProperty(ref _playbackCompleted, value);
    }

    public string PlaybackPromptText
    {
        get => _playbackPromptText;
        private set => SetProperty(ref _playbackPromptText, value);
    }

    public int DiagnosticsErrorCount => LiveDiagnostics.Count(i => i.Severity >= RuleDiagnosticSeverity.Error);
    public int DiagnosticsWarningCount => LiveDiagnostics.Count(i => i.Severity == RuleDiagnosticSeverity.Warning);
    public string DiagnosticsBadgeText => LiveDiagnostics.Count == 0
        ? LocalizationManager.Get("Diag_AllClear")
        : LocalizationManager.Format("Diag_BadgeCountFormat", DiagnosticsErrorCount, DiagnosticsWarningCount);
    public bool HasDiagnosticsIssues => LiveDiagnostics.Count > 0;

    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ResetViewportCommand { get; }
    public ICommand AddPaletteBlockRootCommand { get; }
    public ICommand AddChildThenCommand { get; }
    public ICommand AddChildElseCommand { get; }
    public ICommand AddChildParallelCommand { get; }
    public ICommand MoveSelectedUpCommand { get; }
    public ICommand MoveSelectedDownCommand { get; }
    public ICommand DeleteSelectedStepCommand { get; }
    public ICommand ResetLayoutOffsetsCommand { get; }
    public ICommand ValidateNowCommand { get; }
    public ICommand StartPlaybackCommand { get; }
    public ICommand StepPlaybackTrueCommand { get; }
    public ICommand StepPlaybackFalseCommand { get; }
    public ICommand ResetPlaybackCommand { get; }

    public VisualFlowDesignerViewModel(
        Action notifyStructureChanged,
        Func<AutomationRule> buildRuleSnapshot,
        Func<ActionConfig?> buildCurrentActionTemplate,
        Func<IReadOnlyList<ConditionConfig>> getStagedOrRuleConditions,
        IRuleDiagnosticsService? diagnosticsService,
        IReadOnlyList<AutomationRule>? existingRules)
    {
        _notifyStructureChanged = notifyStructureChanged;
        _buildRuleSnapshot = buildRuleSnapshot;
        _buildCurrentActionTemplate = buildCurrentActionTemplate;
        _getStagedOrRuleConditions = getStagedOrRuleConditions;
        _diagnosticsService = diagnosticsService;
        _existingRules = existingRules ?? Array.Empty<AutomationRule>();

        RebuildPalette();

        ZoomInCommand = new RelayCommand(() => ZoomLevel += 0.12);
        ZoomOutCommand = new RelayCommand(() => ZoomLevel -= 0.12);
        ResetViewportCommand = new RelayCommand(ResetViewport);
        AddPaletteBlockRootCommand = new RelayCommand(p =>
        {
            if (p is FlowPaletteBlock block) AddBlockToTarget(block.StepType, null, "Root");
            else if (p is string key && Enum.TryParse<FlowStepType>(key, out var parsed)) AddBlockToTarget(parsed, null, "Root");
        });
        AddChildThenCommand = new RelayCommand(() => AddBlockToTarget(FlowStepType.Action, SelectedNode, "Then"));
        AddChildElseCommand = new RelayCommand(() => AddBlockToTarget(FlowStepType.Action, SelectedNode, "Else"));
        AddChildParallelCommand = new RelayCommand(() => AddBlockToTarget(FlowStepType.Action, SelectedNode, "Parallel"));
        MoveSelectedUpCommand = new RelayCommand(() => MoveSelectedStep(-1));
        MoveSelectedDownCommand = new RelayCommand(() => MoveSelectedStep(1));
        DeleteSelectedStepCommand = new RelayCommand(DeleteSelectedStep);
        ResetLayoutOffsetsCommand = new RelayCommand(() =>
        {
            _manualOffsets.Clear();
            RebuildGraph();
        });
        ValidateNowCommand = new RelayCommand(RunLiveValidation);
        StartPlaybackCommand = new RelayCommand(StartPlayback);
        StepPlaybackTrueCommand = new RelayCommand(() => StepPlayback(true));
        StepPlaybackFalseCommand = new RelayCommand(() => StepPlayback(false));
        ResetPlaybackCommand = new RelayCommand(ResetPlayback);
    }

    public void RebuildPalette()
    {
        PaletteBlocks.Clear();
        PaletteBlocks.Add(new FlowPaletteBlock
        {
            BlockKey = nameof(FlowStepType.Action),
            StepType = FlowStepType.Action,
            Title = LocalizationManager.GetEnumLabel(FlowStepType.Action),
            Hint = LocalizationManager.Get("FlowDes_PalActionHint"),
            AccentHex = "#10B981"
        });
        PaletteBlocks.Add(new FlowPaletteBlock
        {
            BlockKey = nameof(FlowStepType.IfElse),
            StepType = FlowStepType.IfElse,
            Title = LocalizationManager.GetEnumLabel(FlowStepType.IfElse),
            Hint = LocalizationManager.Get("FlowDes_PalIfHint"),
            AccentHex = "#F59E0B"
        });
        PaletteBlocks.Add(new FlowPaletteBlock
        {
            BlockKey = nameof(FlowStepType.LoopUntil),
            StepType = FlowStepType.LoopUntil,
            Title = LocalizationManager.GetEnumLabel(FlowStepType.LoopUntil),
            Hint = LocalizationManager.Get("FlowDes_PalLoopHint"),
            AccentHex = "#06B6D4"
        });
        PaletteBlocks.Add(new FlowPaletteBlock
        {
            BlockKey = nameof(FlowStepType.WaitForCondition),
            StepType = FlowStepType.WaitForCondition,
            Title = LocalizationManager.GetEnumLabel(FlowStepType.WaitForCondition),
            Hint = LocalizationManager.Get("FlowDes_PalWaitHint"),
            AccentHex = "#A855F7"
        });
        PaletteBlocks.Add(new FlowPaletteBlock
        {
            BlockKey = nameof(FlowStepType.Parallel),
            StepType = FlowStepType.Parallel,
            Title = LocalizationManager.GetEnumLabel(FlowStepType.Parallel),
            Hint = LocalizationManager.Get("FlowDes_PalParallelHint"),
            AccentHex = "#EC4899"
        });
    }

    public void UpdateViewportSize(double width, double height)
    {
        if (width > 50 && height > 50)
        {
            _viewportWidth = width;
            _viewportHeight = height;
            UpdateMinimapViewport();
        }
    }

    public void CenterViewportOnMinimapPoint(double miniX, double miniY)
    {
        double scale = MinimapScale;
        if (scale <= 0.0001) return;

        double worldX = miniX / scale;
        double worldY = miniY / scale;
        PanX = (_viewportWidth / 2.0) - (worldX * ZoomLevel);
        PanY = (_viewportHeight / 2.0) - (worldY * ZoomLevel);
    }

    public void ResetViewport()
    {
        ZoomLevel = 1.0;
        PanX = 28;
        PanY = 24;
    }

    public void SyncFromRuleState(
        TriggerConfig trigger,
        IReadOnlyList<ConditionConfig> rootConditions,
        ConditionMatchMode conditionMode,
        List<FlowStep> rootSteps,
        IReadOnlyList<ActionConfig> flatActions,
        IReadOnlyList<ActionConfig> finallyActions)
    {
        _currentTrigger = trigger.Clone();
        _currentRootConditions = rootConditions.Select(c => c.Clone()).ToList();
        _currentConditionMode = conditionMode;
        _rootSteps = rootSteps;
        _finallyActions = finallyActions.Select(a => a.Clone()).ToList();

        // Keep track of flat actions if no flow steps yet for display clarity
        _flatActionsPreview = flatActions.Select(a => a.Clone()).ToList();
        RebuildGraph();
        RunLiveValidation();
    }

    private List<ActionConfig> _flatActionsPreview = new();

    public void RebuildGraph()
    {
        var previousSelectedId = SelectedNode?.Id;
        Nodes.Clear();
        Edges.Clear();

        double xCenter = 420;
        double currentY = 30;

        // 1. Trigger node
        var trigNode = CreateNode(
            id: "node_trigger",
            kind: FlowNodeKind.Trigger,
            title: LocalizationManager.GetEnumLabel(_currentTrigger.Type),
            subtitle: _currentTrigger.GetSummary(),
            badge: LocalizationManager.Get("FlowDes_BadgeTrigger"),
            accentHex: "#6366F1",
            x: xCenter - 125,
            y: currentY,
            width: 250,
            height: 74);
        Nodes.Add(trigNode);
        currentY += 116;

        FlowNodeItem previousTop = trigNode;

        // 2. Root Condition Gate node (if conditions exist)
        if (_currentRootConditions.Count > 0)
        {
            var gateNode = CreateNode(
                id: "node_gate",
                kind: FlowNodeKind.ConditionGate,
                title: $"{LocalizationManager.Get("Ed_Sec3")} ({LocalizationManager.GetEnumLabel(_currentConditionMode)})",
                subtitle: string.Join(" · ", _currentRootConditions.Take(2).Select(c => c.Summary))
                    + (_currentRootConditions.Count > 2 ? $" (+{_currentRootConditions.Count - 2})" : string.Empty),
                badge: LocalizationManager.Get("FlowDes_BadgeCondition"),
                accentHex: "#F59E0B",
                x: xCenter - 125,
                y: currentY,
                width: 250,
                height: 76);
            Nodes.Add(gateNode);
            AddEdge(previousTop, gateNode, LocalizationManager.Get("FlowDes_EdgePass"), "#F59E0B");
            previousTop = gateNode;
            currentY += 118;
        }

        // 3. FlowSteps (or Flat Actions preview if FlowSteps empty)
        var tailNodes = new List<(FlowNodeItem Node, string Label)>();
        if (_rootSteps.Count > 0)
        {
            var layoutEnd = LayoutStepSequence(_rootSteps, "Main", xCenter, currentY, new[] { (previousTop, string.Empty) });
            currentY = layoutEnd.NextY;
            tailNodes.AddRange(layoutEnd.Tails);
        }
        else if (_flatActionsPreview.Count > 0)
        {
            var prev = previousTop;
            int idx = 0;
            foreach (var act in _flatActionsPreview)
            {
                var node = CreateNode(
                    id: $"flat_{idx++}",
                    kind: FlowNodeKind.Action,
                    title: LocalizationManager.GetEnumLabel(act.Type),
                    subtitle: act.Summary,
                    badge: $"#{idx}",
                    accentHex: "#10B981",
                    x: xCenter - 115,
                    y: currentY,
                    width: 230,
                    height: 70);
                Nodes.Add(node);
                AddEdge(prev, node, string.Empty, "#10B981");
                prev = node;
                currentY += 108;
            }
            tailNodes.Add((prev, string.Empty));
        }
        else
        {
            tailNodes.Add((previousTop, string.Empty));
        }

        // 4. Finally block
        if (_finallyActions.Count > 0)
        {
            var finallyNode = CreateNode(
                id: "node_finally",
                kind: FlowNodeKind.Finally,
                title: LocalizationManager.Get("Ed_Sec6Finally"),
                subtitle: string.Join(" · ", _finallyActions.Take(2).Select(a => a.Summary))
                    + (_finallyActions.Count > 2 ? $" (+{_finallyActions.Count - 2})" : string.Empty),
                badge: "FINALLY",
                accentHex: "#8B5CF6",
                x: xCenter - 125,
                y: currentY + 12,
                width: 250,
                height: 74);
            Nodes.Add(finallyNode);
            foreach (var (tail, lbl) in tailNodes)
            {
                AddEdge(tail, finallyNode, string.IsNullOrEmpty(lbl) ? "Finally" : lbl, "#8B5CF6");
            }
            currentY += 126;
        }

        // Re-compute canvas bounds with comfortable padding
        double maxX = Nodes.Count == 0 ? 900 : Nodes.Max(n => n.X + n.Width) + 180;
        double maxY = Nodes.Count == 0 ? 600 : Nodes.Max(n => n.Y + n.Height) + 160;
        CanvasWidth = Math.Max(980, maxX);
        CanvasHeight = Math.Max(640, maxY);

        RecalculateEdgesGeometry();

        if (!string.IsNullOrEmpty(previousSelectedId))
        {
            SelectedNode = Nodes.FirstOrDefault(n => n.Id == previousSelectedId);
        }

        RefreshPlaybackHighlights();
        UpdateMinimapViewport();
    }

    private (double NextY, List<(FlowNodeItem Node, string Label)> Tails) LayoutStepSequence(
        List<FlowStep> list,
        string branchTag,
        double centerX,
        double startY,
        IReadOnlyList<(FlowNodeItem Node, string Label)> incoming)
    {
        double currentY = startY;
        var currentIncoming = incoming.ToList();

        foreach (var step in list)
        {
            var node = CreateStepNode(step, list, branchTag, centerX - 115, currentY);
            Nodes.Add(node);
            foreach (var (src, lbl) in currentIncoming)
            {
                AddEdge(src, node, lbl, node.AccentHex);
            }

            if (step.StepType == FlowStepType.IfElse)
            {
                double branchY = currentY + 114;
                double leftX = centerX - 190;
                double rightX = centerX + 190;

                var branchTails = new List<(FlowNodeItem, string)>();

                if (step.ThenSteps.Count > 0)
                {
                    var thenRes = LayoutStepSequence(
                        step.ThenSteps,
                        "Then",
                        leftX,
                        branchY,
                        new[] { (node, LocalizationManager.Get("FlowDes_EdgeTrue")) });
                    branchTails.AddRange(thenRes.Tails);
                    currentY = Math.Max(currentY, thenRes.NextY);
                }
                else
                {
                    branchTails.Add((node, LocalizationManager.Get("FlowDes_EdgeTrue")));
                }

                if (step.ElseSteps.Count > 0)
                {
                    var elseRes = LayoutStepSequence(
                        step.ElseSteps,
                        "Else",
                        rightX,
                        branchY,
                        new[] { (node, LocalizationManager.Get("FlowDes_EdgeFalse")) });
                    branchTails.AddRange(elseRes.Tails);
                    currentY = Math.Max(currentY, elseRes.NextY);
                }
                else
                {
                    branchTails.Add((node, LocalizationManager.Get("FlowDes_EdgeFalse")));
                }

                if (step.ThenSteps.Count == 0 && step.ElseSteps.Count == 0)
                {
                    currentY += 116;
                }

                currentIncoming = branchTails;
            }
            else if (step.StepType == FlowStepType.LoopUntil)
            {
                double bodyY = currentY + 112;
                if (step.ThenSteps.Count > 0)
                {
                    var loopRes = LayoutStepSequence(
                        step.ThenSteps,
                        "Loop",
                        centerX + 170,
                        bodyY,
                        new[] { (node, $"x{step.MaxIterations}") });

                    // Back-edge from last loop step back to LoopUntil node
                    foreach (var (tail, _) in loopRes.Tails)
                    {
                        AddEdge(tail, node, "↺", "#06B6D4");
                    }
                    currentY = loopRes.NextY;
                }
                else
                {
                    currentY += 116;
                }
                currentIncoming = new List<(FlowNodeItem, string)> { (node, LocalizationManager.Get("FlowDes_EdgeContinue")) };
            }
            else if (step.StepType == FlowStepType.Parallel)
            {
                int count = Math.Max(1, step.ParallelBranches.Count);
                double branchY = currentY + 114;
                double spacing = 245;
                double leftEdge = centerX - ((count - 1) * spacing / 2.0);

                double maxBranchY = branchY + 60;
                var branchEndTails = new List<(FlowNodeItem, string)>();

                for (int b = 0; b < step.ParallelBranches.Count; b++)
                {
                    double bx = leftEdge + (b * spacing);
                    if (step.ParallelBranches[b].Count > 0)
                    {
                        var bRes = LayoutStepSequence(
                            step.ParallelBranches[b],
                            $"P{b + 1}",
                            bx,
                            branchY,
                            new[] { (node, $"#{b + 1}") });
                        branchEndTails.AddRange(bRes.Tails);
                        maxBranchY = Math.Max(maxBranchY, bRes.NextY);
                    }
                    else
                    {
                        branchEndTails.Add((node, $"#{b + 1}"));
                    }
                }

                var joinNode = CreateNode(
                    id: $"join_{step.Id}",
                    kind: FlowNodeKind.ParallelJoin,
                    title: LocalizationManager.Get("FlowDes_JoinTitle"),
                    subtitle: LocalizationManager.Format("FlowDes_JoinSubtitle", step.ParallelBranches.Count),
                    badge: "JOIN",
                    accentHex: "#EC4899",
                    x: centerX - 95,
                    y: maxBranchY,
                    width: 190,
                    height: 58);
                Nodes.Add(joinNode);

                foreach (var (bt, blbl) in branchEndTails)
                {
                    AddEdge(bt, joinNode, blbl, "#EC4899");
                }

                currentY = maxBranchY + 98;
                currentIncoming = new List<(FlowNodeItem, string)> { (joinNode, string.Empty) };
            }
            else
            {
                currentY += 112;
                currentIncoming = new List<(FlowNodeItem, string)> { (node, string.Empty) };
            }
        }

        return (currentY, currentIncoming);
    }

    private FlowNodeItem CreateNode(
        string id,
        FlowNodeKind kind,
        string title,
        string subtitle,
        string badge,
        string accentHex,
        double x,
        double y,
        double width = 230,
        double height = 74,
        FlowStep? stepRef = null,
        List<FlowStep>? ownerList = null,
        string branchTag = "Main")
    {
        double finalX = x;
        double finalY = y;
        bool hasManual = false;
        if (_manualOffsets.TryGetValue(id, out var offset))
        {
            finalX += offset.X;
            finalY += offset.Y;
            hasManual = true;
        }

        return new FlowNodeItem
        {
            Id = id,
            Kind = kind,
            StepRef = stepRef,
            OwnerList = ownerList,
            BranchTag = branchTag,
            Title = title,
            Subtitle = subtitle,
            KindBadge = badge,
            AccentHex = accentHex,
            X = finalX,
            Y = finalY,
            Width = width,
            Height = height,
            HasManualOffset = hasManual
        };
    }

    private FlowNodeItem CreateStepNode(FlowStep step, List<FlowStep> ownerList, string branchTag, double x, double y)
    {
        var (kind, accent, badge, title) = step.StepType switch
        {
            FlowStepType.IfElse => (FlowNodeKind.IfElse, "#F59E0B", "IF / ELSE", string.IsNullOrWhiteSpace(step.Label) ? LocalizationManager.GetEnumLabel(FlowStepType.IfElse) : step.Label),
            FlowStepType.LoopUntil => (FlowNodeKind.LoopUntil, "#06B6D4", "LOOP", string.IsNullOrWhiteSpace(step.Label) ? LocalizationManager.GetEnumLabel(FlowStepType.LoopUntil) : step.Label),
            FlowStepType.WaitForCondition => (FlowNodeKind.WaitForCondition, "#A855F7", "WAIT", string.IsNullOrWhiteSpace(step.Label) ? LocalizationManager.GetEnumLabel(FlowStepType.WaitForCondition) : step.Label),
            FlowStepType.Parallel => (FlowNodeKind.Parallel, "#EC4899", "PARALLEL", string.IsNullOrWhiteSpace(step.Label) ? LocalizationManager.GetEnumLabel(FlowStepType.Parallel) : step.Label),
            _ => (FlowNodeKind.Action, "#10B981", "ACTION", string.IsNullOrWhiteSpace(step.Label) ? LocalizationManager.GetEnumLabel(step.Action.Type) : step.Label)
        };

        return CreateNode(
            id: $"step_{step.Id}",
            kind: kind,
            title: title,
            subtitle: step.Summary,
            badge: $"{badge} · {branchTag}",
            accentHex: accent,
            x: x,
            y: y,
            width: 230,
            height: 76,
            stepRef: step,
            ownerList: ownerList,
            branchTag: branchTag);
    }

    private void AddEdge(FlowNodeItem from, FlowNodeItem to, string label, string strokeHex)
    {
        Edges.Add(new FlowEdgeItem
        {
            FromNodeId = from.Id,
            ToNodeId = to.Id,
            Label = label,
            StrokeHex = strokeHex
        });
    }

    public void MoveNode(FlowNodeItem node, double deltaX, double deltaY)
    {
        double nx = Math.Max(16, node.X + deltaX);
        double ny = Math.Max(16, node.Y + deltaY);
        double appliedDx = nx - node.X;
        double appliedDy = ny - node.Y;
        node.X = nx;
        node.Y = ny;

        if (_manualOffsets.TryGetValue(node.Id, out var existing))
        {
            _manualOffsets[node.Id] = new Point(existing.X + appliedDx, existing.Y + appliedDy);
        }
        else
        {
            _manualOffsets[node.Id] = new Point(appliedDx, appliedDy);
        }

        if (nx + node.Width + 120 > CanvasWidth) CanvasWidth = nx + node.Width + 160;
        if (ny + node.Height + 120 > CanvasHeight) CanvasHeight = ny + node.Height + 160;

        RecalculateEdgesGeometry();
        UpdateMinimapViewport();
    }

    public void RecalculateEdgesGeometry()
    {
        var map = Nodes.ToDictionary(n => n.Id, n => n, StringComparer.Ordinal);
        foreach (var edge in Edges)
        {
            if (!map.TryGetValue(edge.FromNodeId, out var from) || !map.TryGetValue(edge.ToNodeId, out var to))
            {
                continue;
            }

            double x1 = from.X + (from.Width / 2.0);
            double y1 = from.Y + from.Height;
            double x2 = to.X + (to.Width / 2.0);
            double y2 = to.Y;

            // Back-edge (loop return) routes cleanly around the right side
            if (y1 >= y2)
            {
                double rightX = Math.Max(from.X + from.Width, to.X + to.Width) + 52;
                double sy1 = from.Y + (from.Height / 2.0);
                double sy2 = to.Y + (to.Height / 2.0);
                edge.PathData = string.Format(
                    CultureInfo.InvariantCulture,
                    "M {0:F1},{1:F1} C {2:F1},{1:F1} {2:F1},{3:F1} {4:F1},{3:F1}",
                    from.X + from.Width, sy1, rightX, sy2, to.X + to.Width);
                edge.LabelX = rightX - 10;
                edge.LabelY = (sy1 + sy2) / 2.0 - 10;
            }
            else
            {
                double ctrlOffset = Math.Max(28, (y2 - y1) * 0.48);
                edge.PathData = string.Format(
                    CultureInfo.InvariantCulture,
                    "M {0:F1},{1:F1} C {0:F1},{2:F1} {3:F1},{4:F1} {3:F1},{5:F1}",
                    x1, y1, y1 + ctrlOffset, x2, y2 - ctrlOffset, y2);
                edge.LabelX = ((x1 + x2) / 2.0) - 18;
                edge.LabelY = ((y1 + y2) / 2.0) - 10;
            }
        }
    }

    public bool AddBlockToTarget(FlowStepType stepType, FlowNodeItem? targetNode, string slot = "Auto")
    {
        var step = new FlowStep
        {
            StepType = stepType,
            Label = LocalizationManager.GetEnumLabel(stepType),
            MaxIterations = 5,
            LoopIntervalSeconds = 5,
            WaitTimeoutSeconds = 30
        };

        if (stepType == FlowStepType.Action)
        {
            var act = _buildCurrentActionTemplate() ?? new ActionConfig
            {
                Type = ActionType.ShowNotification,
                NotificationTitle = "ChronoRule",
                NotificationMessage = "{rule} · {app}"
            };
            step.Action = act;
            step.Label = act.Summary;
        }
        else if (stepType is FlowStepType.IfElse or FlowStepType.LoopUntil or FlowStepType.WaitForCondition)
        {
            var conds = _getStagedOrRuleConditions();
            if (conds.Count > 0)
            {
                step.Conditions = conds.Select(c => c.Clone()).ToList();
            }
            else
            {
                step.Conditions.Add(new ConditionConfig
                {
                    Type = ConditionType.IdleState,
                    ExpectedIsIdle = false
                });
            }
        }
        else if (stepType == FlowStepType.Parallel)
        {
            step.ParallelBranches.Add(new List<FlowStep>());
            step.ParallelBranches.Add(new List<FlowStep>());
        }

        List<FlowStep> dest = _rootSteps;
        if (targetNode?.StepRef is not null)
        {
            var p = targetNode.StepRef;
            if (p.StepType == FlowStepType.IfElse)
            {
                dest = string.Equals(slot, "Else", StringComparison.OrdinalIgnoreCase)
                    ? p.ElseSteps
                    : p.ThenSteps;
            }
            else if (p.StepType == FlowStepType.LoopUntil)
            {
                dest = p.ThenSteps;
            }
            else if (p.StepType == FlowStepType.Parallel)
            {
                var branch = new List<FlowStep>();
                p.ParallelBranches.Add(branch);
                dest = branch;
            }
            else if (targetNode.OwnerList is not null)
            {
                int idx = targetNode.OwnerList.IndexOf(p);
                if (idx >= 0)
                {
                    targetNode.OwnerList.Insert(idx + 1, step);
                    _notifyStructureChanged();
                    return true;
                }
            }
        }

        dest.Add(step);
        _notifyStructureChanged();
        return true;
    }

    public bool TryReparentStep(FlowNodeItem draggedNode, FlowNodeItem targetNode, string slot = "Auto")
    {
        if (draggedNode.StepRef is null || draggedNode.OwnerList is null) return false;
        if (draggedNode == targetNode) return false;
        if (IsDescendantStep(draggedNode.StepRef, targetNode.StepRef)) return false;

        draggedNode.OwnerList.Remove(draggedNode.StepRef);

        if (targetNode.StepRef is { } targetStep)
        {
            if (targetStep.StepType == FlowStepType.IfElse)
            {
                if (string.Equals(slot, "Else", StringComparison.OrdinalIgnoreCase))
                    targetStep.ElseSteps.Add(draggedNode.StepRef);
                else
                    targetStep.ThenSteps.Add(draggedNode.StepRef);
            }
            else if (targetStep.StepType == FlowStepType.LoopUntil)
            {
                targetStep.ThenSteps.Add(draggedNode.StepRef);
            }
            else if (targetStep.StepType == FlowStepType.Parallel)
            {
                var branch = targetStep.ParallelBranches.FirstOrDefault() ?? new List<FlowStep>();
                if (targetStep.ParallelBranches.Count == 0) targetStep.ParallelBranches.Add(branch);
                branch.Add(draggedNode.StepRef);
            }
            else if (targetNode.OwnerList is not null)
            {
                int idx = targetNode.OwnerList.IndexOf(targetStep);
                targetNode.OwnerList.Insert(Math.Max(0, idx + 1), draggedNode.StepRef);
            }
            else
            {
                _rootSteps.Add(draggedNode.StepRef);
            }
        }
        else
        {
            _rootSteps.Add(draggedNode.StepRef);
        }

        _notifyStructureChanged();
        return true;
    }

    private static bool IsDescendantStep(FlowStep potentialAncestor, FlowStep? node)
    {
        if (node is null) return false;
        if (ReferenceEquals(potentialAncestor, node)) return true;
        foreach (var t in potentialAncestor.ThenSteps)
            if (IsDescendantStep(t, node)) return true;
        foreach (var e in potentialAncestor.ElseSteps)
            if (IsDescendantStep(e, node)) return true;
        foreach (var b in potentialAncestor.ParallelBranches)
            foreach (var s in b)
                if (IsDescendantStep(s, node)) return true;
        return false;
    }

    private void MoveSelectedStep(int delta)
    {
        if (SelectedNode?.StepRef is null || SelectedNode.OwnerList is null) return;
        int idx = SelectedNode.OwnerList.IndexOf(SelectedNode.StepRef);
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= SelectedNode.OwnerList.Count) return;

        (SelectedNode.OwnerList[idx], SelectedNode.OwnerList[target]) = (SelectedNode.OwnerList[target], SelectedNode.OwnerList[idx]);
        _notifyStructureChanged();
    }

    private void DeleteSelectedStep()
    {
        if (SelectedNode?.StepRef is null || SelectedNode.OwnerList is null) return;
        SelectedNode.OwnerList.Remove(SelectedNode.StepRef);
        SelectedNode = null;
        _notifyStructureChanged();
    }

    public void RunLiveValidation()
    {
        LiveDiagnostics.Clear();
        if (_diagnosticsService is not null)
        {
            var candidate = _buildRuleSnapshot();
            foreach (var issue in _diagnosticsService.AnalyzeSingleRule(candidate, _existingRules))
            {
                LiveDiagnostics.Add(issue);
            }
        }
        OnPropertyChanged(nameof(DiagnosticsErrorCount));
        OnPropertyChanged(nameof(DiagnosticsWarningCount));
        OnPropertyChanged(nameof(DiagnosticsBadgeText));
        OnPropertyChanged(nameof(HasDiagnosticsIssues));
    }

    public void StartPlayback()
    {
        ResetPlayback();
        IsPlaybackMode = true;
        _playbackCursorNode = Nodes.FirstOrDefault(n => n.Kind == FlowNodeKind.Trigger);
        if (_playbackCursorNode is null)
        {
            PlaybackCompleted = true;
            PlaybackPromptText = LocalizationManager.Get("FlowDes_PlaybackDone");
            return;
        }

        _playbackVariables["rule"] = _buildRuleSnapshot().Name;
        _playbackVariables["trigger"] = _playbackCursorNode.Title;
        _playbackVariables["active_min"] = "25";

        _visitedNodeIds.Add(_playbackCursorNode.Id);
        PlaybackTraceLines.Add($"[1] ▶ {_playbackCursorNode.KindBadge}: {_playbackCursorNode.Title}");
        _playbackStepNumber = 1;
        PrepareNextPlaybackPrompt();
        RefreshPlaybackHighlights();
    }

    public void StepPlayback(bool branchDecision)
    {
        if (!IsPlaybackMode || PlaybackCompleted)
        {
            StartPlayback();
            return;
        }

        if (_playbackCursorNode is null)
        {
            PlaybackCompleted = true;
            PlaybackPromptText = LocalizationManager.Get("FlowDes_PlaybackDone");
            return;
        }

        FlowNodeItem? next = null;
        var outEdges = Edges.Where(e => e.FromNodeId == _playbackCursorNode.Id && e.Label != "↺").ToList();

        if (_playbackCursorNode.Kind == FlowNodeKind.IfElse)
        {
            var trueLbl = LocalizationManager.Get("FlowDes_EdgeTrue");
            var falseLbl = LocalizationManager.Get("FlowDes_EdgeFalse");
            var chosenEdge = outEdges.FirstOrDefault(e => e.Label == (branchDecision ? trueLbl : falseLbl))
                ?? (branchDecision ? outEdges.FirstOrDefault() : outEdges.LastOrDefault());

            // Also queue continuation after IfElse? Continuation is already linked from branch tail!
            next = chosenEdge is not null ? Nodes.FirstOrDefault(n => n.Id == chosenEdge.ToNodeId) : null;
            _playbackVariables["last_branch"] = branchDecision ? "THEN" : "ELSE";
        }
        else if (_playbackCursorNode.Kind == FlowNodeKind.ConditionGate)
        {
            _playbackVariables["conditions_ok"] = branchDecision ? "true" : "false";
            if (!branchDecision)
            {
                PlaybackTraceLines.Add($"[{++_playbackStepNumber}] ✕ {LocalizationManager.Get("FlowDes_PlaybackGateBlocked")}");
                PlaybackCompleted = true;
                PlaybackAwaitingBranchDecision = false;
                PlaybackPromptText = LocalizationManager.Get("FlowDes_PlaybackDone");
                RefreshPlaybackHighlights();
                return;
            }
            next = outEdges.FirstOrDefault() is { } ge ? Nodes.FirstOrDefault(n => n.Id == ge.ToNodeId) : null;
        }
        else if (_playbackCursorNode.Kind == FlowNodeKind.LoopUntil)
        {
            if (branchDecision)
            {
                var bodyEdge = outEdges.FirstOrDefault(e => e.Label.StartsWith("x", StringComparison.Ordinal));
                var contEdge = outEdges.FirstOrDefault(e => e.Label == LocalizationManager.Get("FlowDes_EdgeContinue"));
                if (contEdge is not null && Nodes.FirstOrDefault(n => n.Id == contEdge.ToNodeId) is { } contNode)
                {
                    _playbackResumeStack.Push(contNode);
                }
                next = bodyEdge is not null ? Nodes.FirstOrDefault(n => n.Id == bodyEdge.ToNodeId) : contEdge is not null ? Nodes.FirstOrDefault(n => n.Id == contEdge.ToNodeId) : null;
            }
            else
            {
                var contEdge = outEdges.FirstOrDefault(e => e.Label == LocalizationManager.Get("FlowDes_EdgeContinue"));
                next = contEdge is not null ? Nodes.FirstOrDefault(n => n.Id == contEdge.ToNodeId) : null;
            }
        }
        else if (_playbackCursorNode.Kind == FlowNodeKind.Parallel)
        {
            for (int i = outEdges.Count - 1; i >= 1; i--)
            {
                if (Nodes.FirstOrDefault(n => n.Id == outEdges[i].ToNodeId) is { } bNode)
                {
                    _playbackResumeStack.Push(bNode);
                }
            }
            next = outEdges.FirstOrDefault() is { } pe ? Nodes.FirstOrDefault(n => n.Id == pe.ToNodeId) : null;
        }
        else
        {
            next = outEdges.FirstOrDefault() is { } e ? Nodes.FirstOrDefault(n => n.Id == e.ToNodeId) : null;
            if (next is null && _playbackResumeStack.Count > 0)
            {
                next = _playbackResumeStack.Pop();
            }
        }

        if (next is null && _playbackResumeStack.Count > 0)
        {
            next = _playbackResumeStack.Pop();
        }

        if (next is null)
        {
            PlaybackCompleted = true;
            PlaybackAwaitingBranchDecision = false;
            PlaybackPromptText = LocalizationManager.Get("FlowDes_PlaybackDone");
            PlaybackTraceLines.Add($"[✓] {LocalizationManager.Get("FlowDes_PlaybackDone")}");
            RefreshPlaybackHighlights();
            return;
        }

        _playbackCursorNode = next;
        _visitedNodeIds.Add(next.Id);
        _playbackStepNumber++;

        var stepVarKey = next.StepRef is not null ? $"step_{next.StepRef.Id}" : next.Id;
        _playbackVariables[stepVarKey] = "simulated_ok";

        var varsText = string.Join(", ", _playbackVariables.Select(kv => $"{kv.Key}={kv.Value}"));
        PlaybackTraceLines.Add($"[{_playbackStepNumber}] → {next.Title} | Vars: {varsText}");
        PrepareNextPlaybackPrompt();
        RefreshPlaybackHighlights();
    }

    private void PrepareNextPlaybackPrompt()
    {
        if (_playbackCursorNode is null)
        {
            PlaybackAwaitingBranchDecision = false;
            PlaybackPromptText = string.Empty;
            return;
        }

        PlaybackAwaitingBranchDecision = _playbackCursorNode.Kind is FlowNodeKind.IfElse or FlowNodeKind.ConditionGate or FlowNodeKind.LoopUntil;
        PlaybackPromptText = PlaybackAwaitingBranchDecision
            ? LocalizationManager.Format("FlowDes_PlaybackDecideFormat", _playbackCursorNode.Title)
            : LocalizationManager.Format("FlowDes_PlaybackAtNodeFormat", _playbackCursorNode.Title);
    }

    public void ResetPlayback()
    {
        IsPlaybackMode = false;
        PlaybackCompleted = false;
        PlaybackAwaitingBranchDecision = false;
        PlaybackPromptText = string.Empty;
        _playbackCursorNode = null;
        _playbackResumeStack.Clear();
        _visitedNodeIds.Clear();
        _playbackVariables.Clear();
        _playbackStepNumber = 0;
        PlaybackTraceLines.Clear();
        RefreshPlaybackHighlights();
    }

    private void RefreshPlaybackHighlights()
    {
        foreach (var node in Nodes)
        {
            node.IsPlaybackActive = _playbackCursorNode is not null && node.Id == _playbackCursorNode.Id;
            node.IsPlaybackVisited = _visitedNodeIds.Contains(node.Id);
            node.PlaybackBadge = node.IsPlaybackActive
                ? "▶"
                : (node.IsPlaybackVisited ? "✓" : string.Empty);
        }

        foreach (var edge in Edges)
        {
            edge.IsHighlighted = _visitedNodeIds.Contains(edge.FromNodeId) && _visitedNodeIds.Contains(edge.ToNodeId);
        }
    }

    private void UpdateMinimapViewport()
    {
        double scale = MinimapScale;
        if (scale <= 0.0001) return;

        double vx = (-PanX / Math.Max(0.1, ZoomLevel)) * scale;
        double vy = (-PanY / Math.Max(0.1, ZoomLevel)) * scale;
        double vw = (_viewportWidth / Math.Max(0.1, ZoomLevel)) * scale;
        double vh = (_viewportHeight / Math.Max(0.1, ZoomLevel)) * scale;

        MinimapViewX = Math.Clamp(vx, 0, Math.Max(0, MinimapWidth - 16));
        MinimapViewY = Math.Clamp(vy, 0, Math.Max(0, MinimapHeight - 12));
        MinimapViewW = Math.Clamp(vw, 18, MinimapWidth);
        MinimapViewH = Math.Clamp(vh, 14, MinimapHeight);
    }
}
