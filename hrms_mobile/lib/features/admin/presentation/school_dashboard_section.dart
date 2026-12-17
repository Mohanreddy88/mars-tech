import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:intl/intl.dart';

import '../../../core/router/app_router.dart';
import '../../../core/utils/formatters.dart';
import '../../../core/utils/branches.dart';
import '../../../core/utils/company_country.dart';
import '../../../core/widgets/home_tiles.dart';
import '../../school/data/school_dashboard.dart';

/// The school part of the admin Home (school features on), the same figures as the web Dashboard:
/// today, fees, attendance by class, the latest exam (India), absent children and birthdays.
/// Every card opens its page.
class SchoolDashboardSection extends ConsumerWidget {
  const SchoolDashboardSection({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final d = ref.watch(schoolDashboardProvider).valueOrNull;
    if (d == null) return const SizedBox.shrink();
    void open(String r) => Routes.open(GoRouter.of(context), r);

    final attPct = d.studentsTotal == 0 ? 0 : (d.studentsPresent * 100 / d.studentsTotal).round();
    final feePct = d.billedThisMonth == 0 ? 0 : (d.collectedThisMonth * 100 / d.billedThisMonth).round();
    final exams = d.exams;

    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 16),
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        const HomeSectionTitle('Today at a glance'),
        if (d.academicYear != null)
          Padding(
            padding: const EdgeInsets.only(bottom: 8),
            child: Text('Session ${d.academicYear}', style: Theme.of(context).textTheme.labelLarge),
          ),
        // The three things done most (as the website's greeting): collect a fee, take attendance, announce
        Row(children: [
          Expanded(child: _Quick(Icons.currency_rupee, const Color(0xFFEA580C), 'Collect fee', () => open(Routes.schoolFees),
              rupee: ref.watch(companyCountryProvider).valueOrNull?.isIndia ?? false)),
          const SizedBox(width: 8),
          Expanded(child: _Quick(Icons.fact_check_outlined, const Color(0xFF16A34A), 'Attendance', () => open(Routes.schoolAttendance))),
          const SizedBox(width: 8),
          Expanded(child: _Quick(Icons.campaign_outlined, const Color(0xFFDB2777), 'Announce', () => open(Routes.schoolAnnouncements))),
        ]),
        const SizedBox(height: 10),
        GridView.count(
          crossAxisCount: 2,
          shrinkWrap: true,
          physics: const NeverScrollableScrollPhysics(),
          mainAxisSpacing: 10,
          crossAxisSpacing: 10,
          childAspectRatio: 1.75,
          children: [
            _Tile(Icons.school_outlined, const Color(0xFF2563EB), 'Students',
                '${d.studentsTotal}', '${d.classes} classes · ${d.studentsNewThisMonth} new this month', () => open(Routes.schoolChildren)),
            _Tile(Icons.badge_outlined, const Color(0xFF7C3AED), 'Teachers & staff',
                '${d.staffTotal}', '${d.staffOnLeave} on leave today', () => open(Routes.adminEmployees)),
            _Tile(Icons.payments_outlined, const Color(0xFFEA580C), "Today's collection",
                Fmt.money(d.collectedToday), '${d.receiptsToday} ${d.receiptsToday == 1 ? 'receipt' : 'receipts'} · month $feePct%',
                () => open(Routes.schoolFees)),
            _Tile(Icons.how_to_reg, const Color(0xFF16A34A), 'Student attendance',
                d.studentsPresent + d.studentsAbsent == 0 ? '—' : '$attPct%',
                d.studentsPresent + d.studentsAbsent == 0 ? 'Not taken yet today' : '${d.studentsPresent}/${d.studentsTotal} present',
                () => open(Routes.schoolAttendance)),
            _Tile(Icons.person_pin_outlined, const Color(0xFF0891B2), 'Staff attendance',
                d.staffTotal == 0 ? '—' : '${(d.staffPresent * 100 / d.staffTotal).round()}%',
                '${d.staffPresent}/${d.staffTotal} present', () => open(Routes.adminApprovals)),
            _Tile(Icons.campaign_outlined, const Color(0xFFDB2777), 'Notices this month',
                '${d.noticesThisMonth}', 'announcements sent', () => open(Routes.schoolAnnouncements)),
          ],
        ),

        // School groups: the branches side by side (head office, all branches) — tap to open one
        if (d.branchRows.isNotEmpty) ...[
          const HomeSectionTitle('Branches at a glance'),
          for (final b in d.branchRows)
            _Card(
              onTap: () => pickBranch(ref, b['branchId'] as int),
              child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                Row(children: [
                  const Icon(Icons.apartment, size: 18),
                  const SizedBox(width: 6),
                  Expanded(child: Text(b['name'] as String? ?? '', style: const TextStyle(fontWeight: FontWeight.w700))),
                  const Icon(Icons.chevron_right),
                ]),
                const SizedBox(height: 6),
                _Line('Present today', '', '${b['presentToday']}/${b['students']}'),
                _Line('Fees this month', '', '${Fmt.money(b['collectedThisMonth'] as num? ?? 0)} of ${Fmt.money(b['billedThisMonth'] as num? ?? 0)}'),
                if (b['collectionPercent'] != null)
                  _Meter('Collected', ((b['collectionPercent'] as num?) ?? 0).toDouble(), '${b['collectionPercent']}%',
                      low: ((b['collectionPercent'] as num?) ?? 0) < 60),
                if (((b['overdue'] as num?) ?? 0) > 0) _Line('Overdue', '', Fmt.money(b['overdue'] as num)),
                if (b['attendancePercent'] != null) _Line('Attendance (30 days)', '', '${b['attendancePercent']}%'),
                if (d.branchExamName != null && b['examPassPercent'] != null)
                  _Line('${d.branchExamName} pass', '', '${b['examPassPercent']}%'),
                _Line('Staff', '', '${b['staff']}'),
              ]),
            ),
        ],

        // Fees
        const HomeSectionTitle('Fees'),
        _Card(
          onTap: () => open(Routes.schoolFees),
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            if (d.overdue > 0)
              Text('${Fmt.money(d.overdue)} overdue · ${d.overdueStudents} students',
                  style: const TextStyle(color: Color(0xFFB45309), fontWeight: FontWeight.w700)),
            if (d.overdue <= 0) const Text('Nothing overdue', style: TextStyle(color: Color(0xFF15803D))),
            for (final o in d.topOverdue.take(5))
              _Line(o['name'] as String? ?? '', o['className'] as String? ?? '', Fmt.money(o['amount'] as num? ?? 0)),
            if (d.feesByClass.isNotEmpty) ...[
              const SizedBox(height: 10),
              const _Small('Collection by class'),
              for (final c in d.feesByClass)
                _Meter(c['className'] as String? ?? '', ((c['percent'] as num?) ?? 0).toDouble(),
                    '${(c['percent'] as num?) ?? 0}%', low: ((c['percent'] as num?) ?? 0) < 60),
            ],
          ]),
        ),

        // Attendance by class
        if (d.attendanceByClass.isNotEmpty) ...[
          const HomeSectionTitle('Attendance today by class'),
          _Card(
            onTap: () => open(Routes.schoolAttendance),
            child: Column(children: [
              for (final c in d.attendanceByClass)
                () {
                  final total = (c['total'] as num?) ?? 0, present = (c['present'] as num?) ?? 0;
                  final pct = total == 0 ? 0.0 : present * 100 / total;
                  return _Meter(c['className'] as String? ?? '', pct.toDouble(), '$present/$total', low: pct < 75);
                }(),
            ]),
          ),
        ],

        // Exams (India)
        if (exams != null) ...[
          HomeSectionTitle(exams['hasMarks'] == true ? 'Exam results — ${exams['examName']}' : 'Exam results'),
          _Card(
            child: exams['hasMarks'] != true
                ? const Text('No marks entered yet. Top students and weak subjects appear here once marks are in.')
                : Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                    Row(children: [
                      _Stat('${exams['passPercent']}%', 'passed'),
                      _Stat('${exams['average']}%', 'average'),
                      _Stat('${exams['students']}', 'students'),
                    ]),
                    const SizedBox(height: 10),
                    const _Small('Top students'),
                    for (final (i, t) in d.examTop.indexed)
                      _Line('${i + 1}. ${t['name']}', t['className'] as String? ?? '', '${t['percent']}%'),
                    if (d.examWeakSubjects.isNotEmpty) ...[
                      const SizedBox(height: 10),
                      const _Small('Weakest subjects'),
                      for (final s in d.examWeakSubjects) _Line(s['subject'] as String? ?? '', '', '${s['average']}%'),
                    ],
                  ]),
          ),
        ],

        // Absent today
        const HomeSectionTitle('Absent today'),
        _Card(
          onTap: () => open(Routes.schoolAttendance),
          child: d.absentToday.isEmpty
              ? const Text('No one marked absent.')
              : Column(children: [
                  for (final a in d.absentToday.take(10))
                    _Line(a['name'] as String? ?? '', [a['className'], a['reason']].whereType<String>().join(' · '), ''),
                  if (d.absentToday.length > 10) _Line('+ ${d.absentToday.length - 10} more', '', ''),
                ]),
        ),

        // Birthdays and holidays
        if (d.birthdays.isNotEmpty || d.holidays.isNotEmpty) ...[
          const HomeSectionTitle('Birthdays & holidays'),
          _Card(
            child: Column(children: [
              for (final b in d.birthdays) _Line('🎂 ${b['name']}', b['kind'] as String? ?? '', ''),
              for (final h in d.holidays)
                _Line(h['name'] as String? ?? '', '',
                    DateFormat('d MMM').format(DateTime.tryParse('${h['date']}') ?? DateTime.now())),
            ]),
          ),
        ],
      ]),
    );
  }
}

class _Tile extends StatelessWidget {
  const _Tile(this.icon, this.color, this.label, this.value, this.sub, this.onTap);
  final IconData icon;
  final Color color;
  final String label, value, sub;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return Card(
      margin: EdgeInsets.zero,
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisAlignment: MainAxisAlignment.center, children: [
            Row(children: [
              Icon(icon, size: 18, color: color),
              const SizedBox(width: 6),
              Expanded(child: Text(label, style: text.labelMedium, overflow: TextOverflow.ellipsis)),
            ]),
            const SizedBox(height: 4),
            FittedBox(
              fit: BoxFit.scaleDown,
              alignment: Alignment.centerLeft,
              child: Text(value, style: text.titleLarge?.copyWith(fontWeight: FontWeight.w800)),
            ),
            Text(sub, style: text.bodySmall, maxLines: 1, overflow: TextOverflow.ellipsis),
          ]),
        ),
      ),
    );
  }
}

class _Card extends StatelessWidget {
  const _Card({required this.child, this.onTap});
  final Widget child;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) => Card(
        margin: const EdgeInsets.only(top: 4),
        clipBehavior: Clip.antiAlias,
        child: InkWell(onTap: onTap, child: Padding(padding: const EdgeInsets.all(14), child: child)),
      );
}

class _Small extends StatelessWidget {
  const _Small(this.text);
  final String text;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.only(bottom: 4),
        child: Text(text.toUpperCase(),
            style: Theme.of(context).textTheme.labelSmall?.copyWith(letterSpacing: 0.5, fontWeight: FontWeight.w700)),
      );
}

/// A name, a grey detail and a value on the right.
class _Line extends StatelessWidget {
  const _Line(this.title, this.detail, this.value);
  final String title, detail, value;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4),
      child: Row(children: [
        Expanded(
          child: Text.rich(TextSpan(children: [
            TextSpan(text: title, style: const TextStyle(fontWeight: FontWeight.w600)),
            if (detail.isNotEmpty) TextSpan(text: '  $detail', style: text.bodySmall),
          ])),
        ),
        if (value.isNotEmpty) Text(value, style: const TextStyle(fontWeight: FontWeight.w700)),
      ]),
    );
  }
}

/// A class row: name, a bar for the percentage, and the figure.
class _Meter extends StatelessWidget {
  const _Meter(this.name, this.percent, this.value, {this.low = false});
  final String name, value;
  final double percent;
  final bool low;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.symmetric(vertical: 4),
        child: Row(children: [
          SizedBox(width: 80, child: Text(name, overflow: TextOverflow.ellipsis)),
          Expanded(
            child: ClipRRect(
              borderRadius: BorderRadius.circular(4),
              child: LinearProgressIndicator(
                value: (percent / 100).clamp(0, 1),
                minHeight: 8,
                backgroundColor: const Color(0xFFEDF0F5),
                color: low ? const Color(0xFFD97706) : const Color(0xFF2563EB),
              ),
            ),
          ),
          SizedBox(width: 56, child: Text(value, textAlign: TextAlign.right)),
        ]),
      );
}

class _Stat extends StatelessWidget {
  const _Stat(this.value, this.label);
  final String value, label;

  @override
  Widget build(BuildContext context) => Expanded(
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(value, style: Theme.of(context).textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w800)),
          Text(label, style: Theme.of(context).textTheme.bodySmall),
        ]),
      );
}

/// A quick-action button (coloured icon over a label).
class _Quick extends StatelessWidget {
  const _Quick(this.icon, this.color, this.label, this.onTap, {this.rupee = false});
  final IconData icon;
  final Color color;
  final String label;
  final VoidCallback onTap;
  /// India: a rupee icon; otherwise a plain money icon.
  final bool rupee;

  @override
  Widget build(BuildContext context) => Material(
        color: color.withValues(alpha: 0.10),
        borderRadius: BorderRadius.circular(12),
        child: InkWell(
          borderRadius: BorderRadius.circular(12),
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(vertical: 10),
            child: Column(children: [
              Icon(icon == Icons.currency_rupee && !rupee ? Icons.payments_outlined : icon, color: color),
              const SizedBox(height: 4),
              Text(label, style: TextStyle(color: color, fontWeight: FontWeight.w700, fontSize: 12.5)),
            ]),
          ),
        ),
      );
}
