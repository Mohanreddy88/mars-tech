import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/widgets/error_view.dart';
import '../data/homework.dart';
import '../data/school_models.dart';
import '../data/school_repository.dart';
import 'homework_widgets.dart';
import 'school_widgets.dart';

/// Parents: their child's homework — due soon first, then earlier — with a "Done" tick for the family's own use.
class ChildHomeworkScreen extends ConsumerWidget {
  const ChildHomeworkScreen({super.key, required this.childId});
  final int childId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final homework = ref.watch(childHomeworkProvider(childId));
    final name = ref.watch(schoolMeProvider).valueOrNull?.children.where((c) => c.id == childId).firstOrNull?.fullName;
    final heading = Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700);
    return Scaffold(
      appBar: AppBar(
        title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          const Text('Homework'),
          if (name != null) Text(name, style: Theme.of(context).textTheme.bodySmall),
        ]),
      ),
      body: homework.when(
        skipLoadingOnRefresh: true,
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(childHomeworkProvider(childId))),
        data: (h) => RefreshIndicator(
          onRefresh: () => ref.refresh(childHomeworkProvider(childId).future),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(12, 8, 12, 24),
            children: [
              if (h.dueSoon.isEmpty && h.earlier.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(vertical: 60, horizontal: 24),
                  child: Text("No homework yet. You'll see it here when a teacher gives some.", textAlign: TextAlign.center),
                ),
              if (h.dueSoon.isNotEmpty) Padding(padding: const EdgeInsets.all(8), child: Text('Due soon', style: heading)),
              for (final x in h.dueSoon) ChildHomeworkCard(key: ValueKey(x.id), item: x, childId: childId, today: h.today),
              if (h.earlier.isNotEmpty) Padding(padding: const EdgeInsets.all(8), child: Text('Earlier', style: heading)),
              for (final x in h.earlier) ChildHomeworkCard(key: ValueKey(x.id), item: x, childId: childId, today: h.today),
            ],
          ),
        ),
      ),
    );
  }
}

class ChildHomeworkCard extends ConsumerStatefulWidget {
  const ChildHomeworkCard({super.key, required this.item, required this.childId, required this.today});
  final HomeworkItem item;
  final int childId;
  final String today;

  @override
  ConsumerState<ChildHomeworkCard> createState() => _ChildHomeworkCardState();
}

class _ChildHomeworkCardState extends ConsumerState<ChildHomeworkCard> {
  late bool _done = widget.item.done;

  @override
  void didUpdateWidget(ChildHomeworkCard old) {
    super.didUpdateWidget(old);
    if (old.item != widget.item) _done = widget.item.done;   // refreshed
  }

  Future<void> _tick(bool v) async {
    setState(() => _done = v);
    final ok = await attempt(context, () => ref.read(homeworkRepositoryProvider).setDone(widget.item.id, widget.childId, v));
    if (!ok && mounted) setState(() => _done = !v);
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final h = widget.item;
    final soon = h.dueDate.compareTo(widget.today) >= 0;
    final due = h.dueDate == widget.today
        ? 'Due today'
        : h.dueDate == addDays(widget.today, 1)
            ? 'Due tomorrow'
            : 'Due ${hwDay(h.dueDate)}';
    return Card(
      margin: const EdgeInsets.only(bottom: 10),
      child: Padding(
        padding: const EdgeInsets.fromLTRB(16, 8, 8, 12),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Expanded(child: Text(h.subject, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700))),
            Pill(due, tone: soon && !_done ? PillTone.warn : PillTone.neutral),
            Checkbox(value: _done, onChanged: (v) => _tick(v ?? false), semanticLabel: 'Done'),
            GestureDetector(onTap: () => _tick(!_done), child: const Text('Done')),
            const SizedBox(width: 8),
          ]),
          Text(h.text),
          if (h.files.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 6), child: HomeworkFiles(files: h.files)),
          const SizedBox(height: 6),
          Text('${hwDay(h.date)} · ${h.by}', style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
        ]),
      ),
    );
  }
}
