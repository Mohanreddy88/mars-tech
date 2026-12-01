import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/utils/branches.dart';
import '../../school/data/school_repository.dart';
import '../data/admin_repository.dart';

/// Bottom navigation for admin logins: Home, Approvals (with pending count),
/// Employees, Payroll, More. A school group's branch admin gets Home, Staff and More only
/// (approvals and payroll are the head office's).
class AdminHomeShell extends ConsumerWidget {
  const AdminHomeShell({super.key, required this.navigationShell});

  final StatefulNavigationShell navigationShell;

  /// The router's branches: 0 Home, 1 Approvals, 2 Employees, 3 Payroll, 4 More.
  static const _all = [0, 1, 2, 3, 4];
  static const _branchAdmin = [0, 2, 4];

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final branchAdmin = ref.watch(isBranchAdminProvider);
    final pending = branchAdmin
        ? 0
        : (ref.watch(pendingLeavesProvider).valueOrNull?.length ?? 0) +
            (ref.watch(pendingAttendanceProvider).valueOrNull?.length ?? 0);

    final tabs = branchAdmin ? _branchAdmin : _all;
    final shown = tabs.indexOf(navigationShell.currentIndex);
    final destinations = <int, NavigationDestination>{
      0: const NavigationDestination(
        icon: Icon(Icons.space_dashboard_outlined),
        selectedIcon: Icon(Icons.space_dashboard),
        label: 'Home',
      ),
      1: NavigationDestination(
        icon: Badge(
          isLabelVisible: pending > 0,
          label: Text('$pending'),
          child: const Icon(Icons.fact_check_outlined),
        ),
        selectedIcon: Badge(
          isLabelVisible: pending > 0,
          label: Text('$pending'),
          child: const Icon(Icons.fact_check),
        ),
        label: 'Approvals',
      ),
      2: NavigationDestination(
        icon: const Icon(Icons.groups_outlined),
        selectedIcon: const Icon(Icons.groups),
        // A school's tab is "Staff" (the full "Teachers & Staff" doesn't fit a bottom tab)
        label: ref.watch(schoolOnProvider) ? 'Staff' : 'Employees',
      ),
      3: const NavigationDestination(
        icon: Icon(Icons.payments_outlined),
        selectedIcon: Icon(Icons.payments),
        label: 'Payroll',
      ),
      4: const NavigationDestination(
        icon: Icon(Icons.menu),
        selectedIcon: Icon(Icons.menu_open),
        label: 'More',
      ),
    };

    // The phone's back button on Approvals / Employees / Payroll / More returns to Home
    // (instead of closing the app); on Home it behaves as usual.
    return PopScope(
      canPop: navigationShell.currentIndex == 0,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) navigationShell.goBranch(0);
      },
      child: Scaffold(
        body: navigationShell,
        bottomNavigationBar: NavigationBar(
          // A branch admin who somehow reached a hidden tab sees Home highlighted
          selectedIndex: shown < 0 ? 0 : shown,
          onDestinationSelected: (i) => navigationShell.goBranch(
            tabs[i],
            initialLocation: tabs[i] == navigationShell.currentIndex,
          ),
          destinations: [for (final t in tabs) destinations[t]!],
        ),
      ),
    );
  }
}
