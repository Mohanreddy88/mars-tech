import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/router/app_router.dart';
import '../../../core/utils/formatters.dart';
import '../../../core/widgets/error_view.dart';
import '../data/exams.dart';
import '../data/school_repository.dart';
import 'school_widgets.dart';

/// Parents (India schools): their child's exam results, once the school has published them, with the
/// progress card (PDF). Results held back for unpaid fees show only the amount due.
class ChildResultsScreen extends ConsumerWidget {
  const ChildResultsScreen({super.key, required this.childId});
  final int childId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final results = ref.watch(childResultsProvider(childId));
    final name = ref.watch(schoolMeProvider).valueOrNull?.children.where((c) => c.id == childId).firstOrNull?.fullName;
    return Scaffold(
      appBar: AppBar(
        title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          const Text('Results'),
          if (name != null) Text(name, style: Theme.of(context).textTheme.bodySmall),
        ]),
      ),
      body: results.when(
        skipLoadingOnRefresh: true,
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(childResultsProvider(childId))),
        data: (exams) => RefreshIndicator(
          onRefresh: () => ref.refresh(childResultsProvider(childId).future),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(12, 8, 12, 24),
            children: [
              if (exams.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(vertical: 60, horizontal: 24),
                  child: Text("No results yet. You'll see them here when the school publishes them.", textAlign: TextAlign.center),
                ),
              for (final e in exams) ExamResultCard(exam: e, childId: childId, childName: name ?? 'child'),
            ],
          ),
        ),
      ),
    );
  }
}

class ExamResultCard extends ConsumerStatefulWidget {
  const ExamResultCard({super.key, required this.exam, required this.childId, required this.childName});
  final ChildExamResult exam;
  final int childId;
  final String childName;

  @override
  ConsumerState<ExamResultCard> createState() => _ExamResultCardState();
}

class _ExamResultCardState extends ConsumerState<ExamResultCard> {
  bool _opening = false;

  Future<void> _openCard() async {
    setState(() => _opening = true);
    final name = 'Progress-Card-${widget.exam.name}-${widget.childName}'.replaceAll(RegExp(r'[^A-Za-z0-9]+'), '-');
    await openBytes(context, () => ref.read(examsRepositoryProvider).myCard(widget.exam.id, widget.childId), '$name.pdf');
    if (mounted) setState(() => _opening = false);
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    final e = widget.exam;
    final r = e.result;
    return Card(
      margin: const EdgeInsets.only(bottom: 12),
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Row(children: [
            Expanded(child: Text(e.name, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700))),
            if (e.publishedAt != null)
              Text(Fmt.date(e.publishedAt!.add(Duration(minutes: Fmt.utcOffsetMinutes))), style: muted),
          ]),
          const SizedBox(height: 10),
          if (e.state == 'FeesDue') ...[
            Text('${e.name} results are ready. Please clear ${Fmt.money(e.feesDue ?? 0)} of school fees to view them.'
                '${e.canPay ? '' : ' Contact the school office to pay.'}'),
            if (e.canPay) ...[
              const SizedBox(height: 10),
              FilledButton.icon(
                onPressed: () => context.go(Routes.parentFees),
                icon: const Icon(Icons.receipt_long_outlined),
                label: const Text('Pay fees'),
              ),
            ],
          ] else if (e.state != 'Ready' || r == null)
            const Text('Result not ready: some marks are still to come. Please ask the class teacher.')
          else ...[
            Wrap(spacing: 24, runSpacing: 8, children: [
              _Figure('Total', '${marksText(r.total)} / ${marksText(r.maxTotal)}'),
              _Figure('Percentage', '${marksText(r.percent)}%'),
              _Figure('Grade', r.grade ?? '—'),
              _Figure('GPA', marksText(r.gpa)),
              if (r.rank != null) _Figure('Rank in class', '${r.rank}'),
            ]),
            const Divider(height: 24),
            for (final s in r.subjects)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: 4),
                child: Row(children: [
                  Expanded(child: Text(s.countsInTotal ? s.subject : '${s.subject} (not in total)')),
                  if (s.absent)
                    const Pill('Absent', tone: PillTone.warn)
                  else if (s.marks == null)
                    Text('—', style: muted)
                  else ...[
                    Text('${marksText(s.marks)}/${marksText(s.maxMarks)}',
                        style: TextStyle(fontWeight: FontWeight.w600, color: s.failed ? theme.colorScheme.error : null)),
                    if (s.grade != null) ...[const SizedBox(width: 8), Pill(s.grade!, tone: s.failed ? PillTone.bad : PillTone.info)],
                  ],
                ]),
              ),
            if (r.areas.isNotEmpty) ...[
              const SizedBox(height: 10),
              Wrap(spacing: 8, runSpacing: 6, children: [for (final a in r.areas) Pill('${a.area}  ${a.grade}', tone: PillTone.neutral)]),
            ],
            if (r.remark != null) ...[
              const SizedBox(height: 10),
              Text("Teacher's remark: ${r.remark}", style: const TextStyle(fontStyle: FontStyle.italic)),
            ],
            const SizedBox(height: 12),
            OutlinedButton.icon(
              onPressed: _opening ? null : _openCard,
              icon: _opening
                  ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
                  : const Icon(Icons.picture_as_pdf_outlined),
              label: const Text('Progress card'),
            ),
          ],
        ]),
      ),
    );
  }
}

class _Figure extends StatelessWidget {
  const _Figure(this.label, this.value);
  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context).textTheme;
    return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      Text(label, style: t.bodySmall?.copyWith(color: Theme.of(context).colorScheme.onSurfaceVariant)),
      Text(value, style: t.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
    ]);
  }
}
