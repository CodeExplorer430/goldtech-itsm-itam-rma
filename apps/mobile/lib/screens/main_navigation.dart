import 'package:flutter/material.dart';
import '../services/api_service.dart';
import 'qr_scanner_screen.dart';
import 'task_list_screen.dart';

class MainFieldNavigation extends StatefulWidget {
  final MobileApiService apiService;
  final VoidCallback onLogout;

  const MainFieldNavigation({
    super.key,
    required this.apiService,
    required this.onLogout,
  });

  @override
  State<MainFieldNavigation> createState() => _MainFieldNavigationState();
}

class _MainFieldNavigationState extends State<MainFieldNavigation> {
  int _currentIndex = 0;

  void _confirmLogout() {
    final colorScheme = Theme.of(context).colorScheme;
    showDialog<void>(
      context: context,
      builder: (dialogContext) => AlertDialog(
        title: const Text('Sign Out of Terminal', style: TextStyle(fontSize: 16)),
        content: const Text(
          'Are you sure you want to revoke this field session and return to the login screen?',
          style: TextStyle(fontSize: 13),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialogContext),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            onPressed: () {
              Navigator.pop(dialogContext);
              widget.onLogout();
            },
            style: ElevatedButton.styleFrom(
              backgroundColor: colorScheme.error,
              foregroundColor: colorScheme.onError,
            ),
            child: const Text('Sign Out'),
          ),
        ],
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    final screens = [
      TaskListScreen(
        apiService: widget.apiService,
        onOpenScanner: () => setState(() => _currentIndex = 1),
      ),
      QrScannerScreen(
        apiService: widget.apiService,
        isActive: _currentIndex == 1,
      ),
    ];

    final username = widget.apiService.currentUsername ?? 'Technician';
    final isWide = MediaQuery.of(context).size.width >= 600;
    final disableAnimations = MediaQuery.disableAnimationsOf(context);
    final tabFadeDuration = disableAnimations ? Duration.zero : const Duration(milliseconds: 180);

    final animatedStack = IndexedStack(
      index: _currentIndex,
      children: [
        AnimatedOpacity(
          opacity: _currentIndex == 0 ? 1.0 : 0.0,
          duration: tabFadeDuration,
          curve: Curves.easeOut,
          child: screens[0],
        ),
        AnimatedOpacity(
          opacity: _currentIndex == 1 ? 1.0 : 0.0,
          duration: tabFadeDuration,
          curve: Curves.easeOut,
          child: screens[1],
        ),
      ],
    );

    return Scaffold(
      appBar: AppBar(
        title: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const Text(
              'Goldtech Field Terminal',
              style: TextStyle(fontSize: 15, fontWeight: FontWeight.bold),
            ),
            Text(
              'Active Operator: $username',
              style: TextStyle(
                fontSize: 11,
                color: colorScheme.onSurfaceVariant,
              ),
            ),
          ],
        ),
        actions: [
          IconButton(
            icon: const Icon(Icons.logout, size: 20),
            tooltip: 'Sign Out',
            onPressed: _confirmLogout,
          ),
        ],
      ),
      body: isWide
          ? Row(
              children: [
                NavigationRail(
                  selectedIndex: _currentIndex,
                  onDestinationSelected: (index) => setState(() => _currentIndex = index),
                  labelType: NavigationRailLabelType.all,
                  indicatorColor: colorScheme.primary.withAlpha(30),
                  destinations: const [
                    NavigationRailDestination(
                      icon: Icon(Icons.assignment_outlined),
                      selectedIcon: Icon(Icons.assignment),
                      label: Text('Field Tasks'),
                    ),
                    NavigationRailDestination(
                      icon: Icon(Icons.qr_code_scanner_outlined),
                      selectedIcon: Icon(Icons.qr_code_scanner),
                      label: Text('Scan QR'),
                    ),
                  ],
                ),
                const VerticalDivider(thickness: 1, width: 1),
                Expanded(child: animatedStack),
              ],
            )
          : animatedStack,
      bottomNavigationBar: isWide
          ? null
          : NavigationBar(
              selectedIndex: _currentIndex,
              onDestinationSelected: (index) => setState(() => _currentIndex = index),
              indicatorColor: colorScheme.primary.withAlpha(30),
              destinations: const [
                NavigationDestination(
                  icon: Icon(Icons.assignment_outlined),
                  selectedIcon: Icon(Icons.assignment),
                  label: 'Field Tasks',
                ),
                NavigationDestination(
                  icon: Icon(Icons.qr_code_scanner_outlined),
                  selectedIcon: Icon(Icons.qr_code_scanner),
                  label: 'Scan QR',
                ),
              ],
            ),
    );
  }
}
