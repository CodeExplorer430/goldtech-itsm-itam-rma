import 'package:flutter/material.dart';
import '../main.dart';
import '../models/field_task_model.dart';
import '../services/api_service.dart';
import '../widgets/field_transitions.dart';
import 'asset_detail_screen.dart';

class TaskListScreen extends StatefulWidget {
  final MobileApiService apiService;
  final VoidCallback onOpenScanner;

  const TaskListScreen({
    super.key,
    required this.apiService,
    required this.onOpenScanner,
  });

  @override
  State<TaskListScreen> createState() => _TaskListScreenState();
}

class _TaskListScreenState extends State<TaskListScreen> {
  List<FieldTaskModel> _tasks = const [];
  String? _nextCursor;
  bool _isLoading = true;
  bool _isLoadingMore = false;
  Object? _loadError;
  String? _loadMoreError;
  int _requestGeneration = 0;

  @override
  void initState() {
    super.initState();
    _loadTasks();
  }

  Future<void> _loadTasks() async {
    final generation = ++_requestGeneration;
    if (_tasks.isEmpty || _loadError != null) {
      setState(() {
        _isLoading = true;
        _loadError = null;
        _loadMoreError = null;
      });
    } else {
      setState(() {
        _loadMoreError = null;
      });
    }

    try {
      final page = await widget.apiService.getFieldTasksPage();
      if (!mounted || generation != _requestGeneration) return;
      setState(() {
        _tasks = page.items;
        _nextCursor = page.nextCursor;
        _loadError = null;
        _loadMoreError = null;
        _isLoading = false;
        _isLoadingMore = false;
      });
    } catch (error) {
      if (!mounted || generation != _requestGeneration) return;
      setState(() {
        _loadError = error;
        _isLoading = false;
        _isLoadingMore = false;
      });
    }
  }

  Future<void> _loadMoreTasks() async {
    final cursor = _nextCursor;
    if (_isLoadingMore || cursor == null || cursor.isEmpty) return;

    final generation = _requestGeneration;
    setState(() {
      _isLoadingMore = true;
      _loadMoreError = null;
    });

    try {
      final page = await widget.apiService.getFieldTasksPage(after: cursor);
      if (!mounted || generation != _requestGeneration) return;
      final existingIds = _tasks.map((t) => t.id).toSet();
      final appended = page.items.where((t) => !existingIds.contains(t.id));
      setState(() {
        _tasks = [..._tasks, ...appended];
        _nextCursor = page.nextCursor;
        _isLoadingMore = false;
        _loadMoreError = null;
      });
    } catch (error) {
      if (!mounted || generation != _requestGeneration) return;
      setState(() {
        _isLoadingMore = false;
        _loadMoreError = error.toString();
      });
    }
  }

  Future<void> _openAssetDetail(FieldTaskModel task) async {
    await Navigator.push(
      context,
      FieldPageRoute(
        builder: (context) => AssetDetailScreen(
          asset: task.asset,
          apiService: widget.apiService,
        ),
      ),
    );
    if (mounted) {
      _loadTasks();
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final statusColors = FieldStatusColors.of(context);

    return Scaffold(
      appBar: AppBar(
        title: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const Text(
              'Assigned Equipment',
              style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
            ),
            Text(
              'On-site checks and equipment details',
              style: TextStyle(fontSize: 11, color: colorScheme.onSurfaceVariant),
            ),
          ],
        ),
        actions: [
          IconButton(
            icon: const Icon(Icons.refresh),
            tooltip: 'Refresh equipment',
            onPressed: _loadTasks,
          ),
        ],
      ),
      body: _buildBody(context, theme, colorScheme, statusColors),
      floatingActionButton: FloatingActionButton.extended(
        backgroundColor: colorScheme.primary,
        foregroundColor: colorScheme.onPrimary,
        onPressed: widget.onOpenScanner,
        icon: const Icon(Icons.qr_code_scanner),
        label: const Text('Scan Equipment QR'),
      ),
    );
  }

  Widget _buildBody(
    BuildContext context,
    ThemeData theme,
    ColorScheme colorScheme,
    FieldStatusColors statusColors,
  ) {
    if (_isLoading && _tasks.isEmpty) {
      return Center(
        child: CircularProgressIndicator(color: colorScheme.primary),
      );
    }

    if (_loadError != null && _tasks.isEmpty) {
      final error = _loadError!;
      final isNetwork = error is ApiException && error.code == 'network_error';

      return Center(
        child: Padding(
          padding: const EdgeInsets.all(24.0),
          child: Card(
            elevation: 0,
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(12),
              side: BorderSide(color: colorScheme.outline),
            ),
            child: Padding(
              padding: const EdgeInsets.all(24.0),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(Icons.cloud_off, size: 40, color: statusColors.warning),
                  const SizedBox(height: 12),
                  Text(
                    isNetwork ? 'Equipment Service Unreachable' : 'Unable to Load Equipment',
                    style: theme.textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                      color: colorScheme.onSurface,
                    ),
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: 8),
                  Text(
                    error.toString(),
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: colorScheme.onSurfaceVariant,
                    ),
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: 16),
                  ElevatedButton.icon(
                    style: ElevatedButton.styleFrom(
                      backgroundColor: colorScheme.primary,
                      foregroundColor: colorScheme.onPrimary,
                      minimumSize: const Size(0, 48),
                    ),
                    onPressed: _loadTasks,
                    icon: const Icon(Icons.refresh, size: 16),
                    label: const Text('Retry Connection'),
                  ),
                ],
              ),
            ),
          ),
        ),
      );
    }

    if (_tasks.isEmpty) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(32.0),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(Icons.inbox_outlined, size: 48, color: colorScheme.outline),
              const SizedBox(height: 12),
              Text(
                'No Assigned Equipment',
                style: theme.textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.bold,
                  color: colorScheme.onSurface,
                ),
              ),
              const SizedBox(height: 6),
              Text(
                'No equipment is currently assigned to you for on-site checks.',
                style: theme.textTheme.bodySmall?.copyWith(
                  color: colorScheme.onSurfaceVariant,
                ),
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: 16),
              OutlinedButton.icon(
                style: OutlinedButton.styleFrom(minimumSize: const Size(0, 48)),
                onPressed: widget.onOpenScanner,
                icon: const Icon(Icons.qr_code_scanner, size: 16),
                label: const Text('Scan Equipment QR'),
              ),
            ],
          ),
        ),
      );
    }

    final showFooter = _nextCursor != null || _loadMoreError != null;
    return RefreshIndicator(
      onRefresh: _loadTasks,
      child: ListView.separated(
        padding: const EdgeInsets.fromLTRB(16, 16, 16, 88),
        itemCount: _tasks.length + (showFooter ? 1 : 0),
        separatorBuilder: (_, _) => const SizedBox(height: 12),
        itemBuilder: (context, index) {
          if (index == _tasks.length) {
            return _buildLoadMoreFooter(theme, colorScheme);
          }
          return _buildTaskCard(_tasks[index], theme, colorScheme, statusColors);
        },
      ),
    );
  }

  Widget _buildLoadMoreFooter(ThemeData theme, ColorScheme colorScheme) {
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4.0),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          if (_loadMoreError != null) ...[
            Text(
              'Could not load more equipment: $_loadMoreError',
              style: theme.textTheme.bodySmall?.copyWith(color: colorScheme.error),
              textAlign: TextAlign.center,
            ),
            const SizedBox(height: 8),
          ],
          if (_nextCursor != null)
            OutlinedButton.icon(
              style: OutlinedButton.styleFrom(minimumSize: const Size(0, 48)),
              onPressed: _isLoadingMore ? null : _loadMoreTasks,
              icon: _isLoadingMore
                  ? SizedBox(
                      width: 16,
                      height: 16,
                      child: CircularProgressIndicator(
                        strokeWidth: 2,
                        color: colorScheme.primary,
                      ),
                    )
                  : const Icon(Icons.expand_more, size: 18),
              label: Text(_isLoadingMore ? 'Loading...' : 'Load more'),
            ),
        ],
      ),
    );
  }

  Widget _buildTaskCard(
    FieldTaskModel task,
    ThemeData theme,
    ColorScheme colorScheme,
    FieldStatusColors statusColors,
  ) {
    final conditionLabel =
        (task.condition != null && task.condition!.trim().isNotEmpty)
            ? task.condition!.trim()
            : 'Condition Not Recorded';
    final (condColor, condIcon) =
        statusColors.styleForCondition(task.condition, colorScheme);
    final descriptionText =
        (task.description != null && task.description!.trim().isNotEmpty)
            ? task.description!.trim()
            : 'No description recorded';
    final locationText =
        (task.location != null && task.location!.trim().isNotEmpty)
            ? task.location!.trim()
            : 'Location not recorded';

    return Card(
      elevation: 0,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(12),
        side: BorderSide(color: colorScheme.outline),
      ),
      child: InkWell(
        borderRadius: BorderRadius.circular(12),
        onTap: () => _openAssetDetail(task),
        child: Padding(
          padding: const EdgeInsets.all(16.0),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Flexible(
                    child: Text(
                      task.serviceTag,
                      overflow: TextOverflow.ellipsis,
                      style: TextStyle(
                        fontFamily: 'monospace',
                        fontWeight: FontWeight.bold,
                        fontSize: 13,
                        color: colorScheme.primary,
                      ),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Container(
                    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                    decoration: BoxDecoration(
                      color: condColor.withAlpha(24),
                      borderRadius: BorderRadius.circular(999),
                      border: Border.all(color: condColor.withAlpha(70)),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(condIcon, size: 12, color: condColor),
                        const SizedBox(width: 4),
                        Text(
                          conditionLabel,
                          style: TextStyle(
                            color: condColor,
                            fontSize: 11,
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 8),
              Text(
                descriptionText,
                style: theme.textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.w600,
                  color: colorScheme.onSurface,
                ),
              ),
              const SizedBox(height: 6),
              Row(
                children: [
                  Icon(Icons.location_on_outlined, size: 14, color: colorScheme.onSurfaceVariant),
                  const SizedBox(width: 4),
                  Expanded(
                    child: Text(
                      locationText,
                      style: theme.textTheme.bodySmall?.copyWith(
                        color: colorScheme.onSurfaceVariant,
                      ),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 4),
              Row(
                children: [
                  Icon(Icons.engineering_outlined, size: 14, color: colorScheme.onSurfaceVariant),
                  const SizedBox(width: 4),
                  Expanded(
                    child: Text(
                      task.technicianId != null
                          ? 'Assigned to technician · v${task.version}'
                          : 'Equipment record · v${task.version}',
                      style: theme.textTheme.bodySmall?.copyWith(
                        color: colorScheme.onSurfaceVariant,
                      ),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      style: OutlinedButton.styleFrom(
                        minimumSize: const Size(0, 48),
                      ),
                      icon: const Icon(Icons.fact_check_outlined, size: 16),
                      label: const Text('Check Equipment'),
                      onPressed: () => _openAssetDetail(task),
                    ),
                  ),
                  const SizedBox(width: 8),
                  IconButton.outlined(
                    style: IconButton.styleFrom(
                      minimumSize: const Size(48, 48),
                    ),
                    tooltip: 'Scan Equipment QR',
                    icon: const Icon(Icons.qr_code_scanner, size: 18),
                    onPressed: widget.onOpenScanner,
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}
