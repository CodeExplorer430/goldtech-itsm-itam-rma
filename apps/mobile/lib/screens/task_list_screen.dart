import 'package:flutter/material.dart';
import '../models/field_task_model.dart';
import '../services/api_service.dart';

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
  late Future<List<FieldTaskModel>> _tasksFuture;

  @override
  void initState() {
    super.initState();
    _loadTasks();
  }

  void _loadTasks() {
    setState(() {
      _tasksFuture = widget.apiService.getFieldTasks();
    });
  }

  Color _getPriorityColor(String priority) {
    switch (priority.toLowerCase()) {
      case 'urgent':
      case 'high':
        return const Color(0xFFB63C45); // Danger
      case 'medium':
        return const Color(0xFFA56713); // Warning
      default:
        return const Color(0xFF596A7E); // Secondary
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('Assigned Field Tasks', style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold)),
            Text('Goldtech Technician Field Workbench', style: TextStyle(fontSize: 11, color: Color(0xFF596A7E))),
          ],
        ),
        actions: [
          IconButton(
            icon: const Icon(Icons.refresh),
            tooltip: 'Sync tasks',
            onPressed: _loadTasks,
          ),
        ],
      ),
      body: FutureBuilder<List<FieldTaskModel>>(
        future: _tasksFuture,
        builder: (context, snapshot) {
          if (snapshot.connectionState == ConnectionState.waiting) {
            return const Center(
              child: CircularProgressIndicator(color: Color(0xFF13548F)),
            );
          }

          if (snapshot.hasError) {
            final error = snapshot.error;
            final isNetwork = error is ApiException && error.code == 'network_error';

            return Center(
              child: Padding(
                padding: const EdgeInsets.all(24.0),
                child: Card(
                  elevation: 1,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(16),
                    side: const BorderSide(color: Color(0xFFD9E3EF)),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(24.0),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const Icon(Icons.cloud_off, size: 40, color: Color(0xFFA56713)),
                        const SizedBox(height: 12),
                        Text(
                          isNetwork ? 'Backend Task Service Unreachable' : 'Task Queue Notice',
                          style: const TextStyle(fontSize: 15, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
                          textAlign: TextAlign.center,
                        ),
                        const SizedBox(height: 8),
                        Text(
                          error.toString(),
                          style: const TextStyle(fontSize: 12, color: Color(0xFF596A7E)),
                          textAlign: TextAlign.center,
                        ),
                        const SizedBox(height: 16),
                        ElevatedButton.icon(
                          style: ElevatedButton.styleFrom(
                            backgroundColor: const Color(0xFF13548F),
                            foregroundColor: Colors.white,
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

          final tasks = snapshot.data ?? [];
          if (tasks.isEmpty) {
            return Center(
              child: Padding(
                padding: const EdgeInsets.all(32.0),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(Icons.inbox_outlined, size: 48, color: Color(0xFFD9E3EF)),
                    const SizedBox(height: 12),
                    const Text(
                      'No Field Tasks Assigned',
                      style: TextStyle(fontSize: 15, fontWeight: FontWeight.bold, color: Color(0xFF233449)),
                    ),
                    const SizedBox(height: 6),
                    const Text(
                      'You have no pending on-site equipment maintenance tasks in your technician queue.',
                      style: TextStyle(fontSize: 12, color: Color(0xFF596A7E)),
                      textAlign: TextAlign.center,
                    ),
                    const SizedBox(height: 16),
                    OutlinedButton.icon(
                      onPressed: widget.onOpenScanner,
                      icon: const Icon(Icons.qr_code_scanner, size: 16),
                      label: const Text('Scan Equipment On-Site'),
                    ),
                  ],
                ),
              ),
            );
          }

          return RefreshIndicator(
            onRefresh: () async => _loadTasks(),
            child: ListView.separated(
              padding: const EdgeInsets.all(16),
              itemCount: tasks.length,
              separatorBuilder: (_, _) => const SizedBox(height: 12),
              itemBuilder: (context, index) {
                final task = tasks[index];
                return Card(
                  elevation: 1,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(12),
                    side: const BorderSide(color: Color(0xFFD9E3EF)),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(16.0),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          children: [
                            Text(
                              task.taskNumber,
                              style: const TextStyle(
                                fontFamily: 'monospace',
                                fontWeight: FontWeight.bold,
                                fontSize: 13,
                                color: Color(0xFF13548F),
                              ),
                            ),
                            Container(
                              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                              decoration: BoxDecoration(
                                color: _getPriorityColor(task.priority).withAlpha(25),
                                borderRadius: BorderRadius.circular(6),
                              ),
                              child: Text(
                                task.priority,
                                style: TextStyle(
                                  color: _getPriorityColor(task.priority),
                                  fontSize: 11,
                                  fontWeight: FontWeight.bold,
                                ),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        Text(
                          task.title,
                          style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w600, color: Color(0xFF233449)),
                        ),
                        const SizedBox(height: 6),
                        Row(
                          children: [
                            const Icon(Icons.location_on_outlined, size: 14, color: Color(0xFF596A7E)),
                            const SizedBox(width: 4),
                            Expanded(
                              child: Text(
                                task.location,
                                style: const TextStyle(fontSize: 12, color: Color(0xFF596A7E)),
                              ),
                            ),
                          ],
                        ),
                        if (task.relatedServiceTag != null) ...[
                          const SizedBox(height: 6),
                          Row(
                            children: [
                              const Icon(Icons.qr_code, size: 14, color: Color(0xFFBD9B48)),
                              const SizedBox(width: 4),
                              Expanded(
                                child: Text(
                                  'Target Asset: ${task.relatedServiceTag}',
                                  overflow: TextOverflow.ellipsis,
                                  style: const TextStyle(
                                    fontSize: 12,
                                    color: Color(0xFF233449),
                                    fontWeight: FontWeight.w500,
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ],
                        const SizedBox(height: 12),
                        SizedBox(
                          width: double.infinity,
                          child: OutlinedButton.icon(
                            icon: const Icon(Icons.qr_code_scanner, size: 16),
                            label: const Text('Scan & Inspect Target Equipment'),
                            onPressed: widget.onOpenScanner,
                          ),
                        ),
                      ],
                    ),
                  ),
                );
              },
            ),
          );
        },
      ),
      floatingActionButton: FloatingActionButton.extended(
        backgroundColor: const Color(0xFF13548F),
        foregroundColor: Colors.white,
        onPressed: widget.onOpenScanner,
        icon: const Icon(Icons.qr_code_scanner),
        label: const Text('Scan QR Code'),
      ),
    );
  }
}
