import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../utils/branches.dart';

/// App-bar button for school groups: the head office picks a branch (or all branches); a branch
/// admin sees their branch's name. Hidden when the company has no branches.
class BranchPicker extends ConsumerWidget {
  const BranchPicker({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final info = ref.watch(branchInfoProvider).valueOrNull;
    if (info == null || !info.hasBranches) return const SizedBox.shrink();
    final label = info.currentName ?? 'All branches';

    if (info.isBranchAdmin) {
      return Padding(
        padding: const EdgeInsets.symmetric(horizontal: 4),
        child: Chip(
          avatar: const Icon(Icons.apartment, size: 16),
          label: Text(label, overflow: TextOverflow.ellipsis),
          visualDensity: VisualDensity.compact,
        ),
      );
    }

    return PopupMenuButton<int>(
      tooltip: 'Branch',
      initialValue: info.currentBranchId ?? 0,
      onSelected: (id) => pickBranch(ref, id == 0 ? null : id),
      itemBuilder: (_) => [
        const PopupMenuItem(value: 0, child: Text('All branches')),
        for (final b in info.active) PopupMenuItem(value: b.id, child: Text(b.name)),
      ],
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 8),
        child: Row(mainAxisSize: MainAxisSize.min, children: [
          const Icon(Icons.apartment, size: 20),
          const SizedBox(width: 4),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 110),
            child: Text(label, overflow: TextOverflow.ellipsis, style: const TextStyle(fontSize: 13)),
          ),
          const Icon(Icons.arrow_drop_down),
        ]),
      ),
    );
  }
}
