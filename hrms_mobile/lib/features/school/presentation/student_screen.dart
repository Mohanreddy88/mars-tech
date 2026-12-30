import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';
import 'package:url_launcher/url_launcher.dart';

import 'school_widgets.dart' show phoneText;
import '../../../core/utils/company_country.dart';
import '../data/bus.dart';
import '../../../core/widgets/error_view.dart';
import '../data/school_admin.dart';
import '../data/school_models.dart' show ymdToDate, schoolToday;
import 'bus_screens.dart' show BusWays;
import 'admin_setup_screens.dart' show ChildFormScreen;
import 'setup_widgets.dart';
import '../../../core/widgets/person_avatar.dart';

final _studentProvider = FutureProvider.autoDispose.family<ChildRecord, int>((ref, id) => ref.watch(schoolAdminProvider).child(id));

/// One student's page (the web's Students → student): details, parents, brothers and sisters,
/// health and notes; Edit opens the usual child form. [initial] shows straight away from the list
/// while the latest copy loads.
class StudentScreen extends ConsumerStatefulWidget {
  const StudentScreen({super.key, required this.id, this.initial});
  final int id;
  final ChildRecord? initial;

  @override
  ConsumerState<StudentScreen> createState() => _StudentScreenState();
}

class _StudentScreenState extends ConsumerState<StudentScreen> {
  /// Something was saved or deleted here: the list behind should reload.
  bool _changed = false;

  Future<void> _edit(ChildRecord c) async {
    final saved = await Navigator.of(context).push<Object>(MaterialPageRoute(builder: (_) => ChildFormScreen(child: c)));
    if (saved == null || !mounted) return;
    _changed = true;
    if (saved == true) {
      Navigator.pop(context, true); // deleted
    } else {
      ref.invalidate(_studentProvider(widget.id));
    }
  }

  @override
  Widget build(BuildContext context) {
    final async = ref.watch(_studentProvider(widget.id));
    final c = async.valueOrNull ?? widget.initial;
    return PopScope(
      canPop: false,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) Navigator.pop(context, _changed ? true : null);
      },
      child: Scaffold(
        appBar: AppBar(
          title: Text(c?.fullName ?? 'Student'),
          actions: [
            if (c != null) TextButton.icon(onPressed: () => _edit(c), icon: const Icon(Icons.edit_outlined, size: 18), label: const Text('Edit')),
          ],
        ),
        body: c == null
            ? async.when(
                loading: () => const Center(child: CircularProgressIndicator()),
                error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(_studentProvider(widget.id))),
                data: (_) => const SizedBox.shrink(),
              )
            : RefreshIndicator(
                onRefresh: () => ref.refresh(_studentProvider(widget.id).future),
                child: _body(context, c),
              ),
      ),
    );
  }

  Widget _body(BuildContext context, ChildRecord c) {
    final theme = Theme.of(context);
    final muted = theme.colorScheme.onSurfaceVariant;
    String? day(String? ymd) => ymd == null ? null : DateFormat('d MMM yyyy').format(ymdToDate(ymd));
    return ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 32), children: [
      // ── Head card ──
      Card(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Row(children: [
            PersonAvatar(kind: AvatarKind.student, gender: c.gender, radius: 28),
            const SizedBox(width: 14),
            Expanded(
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(c.fullName, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
                const SizedBox(height: 2),
                Text([c.className ?? 'No class', if (c.admissionNo != null) 'Adm. no. ${c.admissionNo}'].join(' · '),
                    style: TextStyle(color: muted)),
                const SizedBox(height: 6),
                Wrap(spacing: 6, runSpacing: 4, children: [
                  _chip(context, c.isActive ? 'At the school' : 'Left the school', c.isActive ? Colors.green : Colors.grey),
                  if (c.medicalNotes != null) _chip(context, 'Medical notes', Colors.red),
                ]),
              ]),
            ),
          ]),
        ),
      ),
      // ── Details ──
      const SectionTitle('Details'),
      _row(Icons.cake_outlined, 'Date of birth', c.dateOfBirth == null ? null : '${day(c.dateOfBirth)} (${_age(c.dateOfBirth!)})'),
      _row(Icons.wc_outlined, 'Gender', c.gender),
      _row(Icons.class_outlined, 'Class', c.className),
      _row(Icons.schedule_outlined, 'Session', c.sessionType),
      _row(Icons.event_available_outlined, 'Joined on', day(c.joinedOn)),
      _row(Icons.tag, 'Admission no.', c.admissionNo),
      // ── Parents ──
      const SectionTitle('Parents'),
      if (c.parents.isEmpty) Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: Text('No parent linked yet.', style: TextStyle(color: muted))),
      for (final p in c.parents)
        ListTile(
          contentPadding: EdgeInsets.zero,
          leading: const Icon(Icons.person_outline),
          title: Text(p.fullName),
          subtitle: Text([p.relationship, if (p.phone != null) phoneText(p.phone)].join(' · ')),
          trailing: p.phone == null
              ? null
              : IconButton(
                  tooltip: 'Call',
                  icon: const Icon(Icons.call_outlined),
                  onPressed: () => launchUrl(Uri(scheme: 'tel', path: p.phone)),
                ),
        ),
      if (c.noMotherOnRecord) Text('No mother on record.', style: TextStyle(color: muted)),
      if (c.noFatherOnRecord) Text('No father on record.', style: TextStyle(color: muted)),
      // ── Brothers and sisters ──
      if (c.siblings.isNotEmpty) ...[
        const SectionTitle('Brothers and sisters'),
        for (final s in c.siblings)
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.people_outline),
            title: Text(s.fullName, style: TextStyle(color: s.isActive ? null : Colors.grey)),
            subtitle: Text([s.via, if (s.className != null) s.className!].join(' · ')),
            trailing: const Icon(Icons.chevron_right),
            onTap: () async {
              final changed = await Navigator.of(context).push<Object>(MaterialPageRoute(builder: (_) => StudentScreen(id: s.id)));
              if (changed != null && mounted) {
                _changed = true;
                ref.invalidate(_studentProvider(widget.id));
              }
            },
          ),
      ],
      // ── School bus (India; changed on the web) ──
      if (ref.watch(companyCountryProvider).valueOrNull?.isIndia ?? false)
        if (ref.watch(childBusProvider(c.id)).valueOrNull case final bus?) ...[const SectionTitle('School bus'), BusWays(bus: bus)],
      // ── Health and safety ──
      const SectionTitle('Health and safety'),
      _row(Icons.medical_information_outlined, 'Allergies / medical notes', c.medicalNotes),
      _row(Icons.contact_emergency_outlined, 'Emergency contact', c.emergencyContactName),
      if (c.emergencyContactPhone != null)
        ListTile(
          contentPadding: EdgeInsets.zero,
          dense: true,
          leading: const Icon(Icons.phone_outlined),
          title: const Text('Emergency phone'),
          subtitle: Text(phoneText(c.emergencyContactPhone)),
          trailing: IconButton(
            tooltip: 'Call',
            icon: const Icon(Icons.call_outlined),
            onPressed: () => launchUrl(Uri(scheme: 'tel', path: c.emergencyContactPhone)),
          ),
        ),
      if (c.notes != null) ...[
        const SectionTitle('Other notes'),
        Padding(padding: const EdgeInsets.only(top: 6), child: Text(c.notes!)),
      ],
      const SizedBox(height: 20),
      FilledButton.icon(onPressed: () => _edit(c), icon: const Icon(Icons.edit_outlined), label: const Text('Edit details')),
    ]);
  }

  static Widget _chip(BuildContext context, String text, Color color) => Container(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
        decoration: BoxDecoration(color: color.withValues(alpha: 0.12), borderRadius: BorderRadius.circular(20)),
        child: Text(text, style: TextStyle(color: color, fontSize: 12, fontWeight: FontWeight.w600)),
      );

  /// A label and value; "Not set" when empty.
  Widget _row(IconData icon, String label, String? value) => ListTile(
        contentPadding: EdgeInsets.zero,
        dense: true,
        leading: Icon(icon),
        title: Text(label),
        subtitle: Text(value ?? 'Not set', style: value == null ? const TextStyle(color: Colors.grey) : null),
      );

  /// "6 years 3 months" on the school's today.
  static String _age(String dob) {
    final b = ymdToDate(dob);
    final t = ymdToDate(schoolToday());
    var months = (t.year - b.year) * 12 + t.month - b.month;
    if (t.day < b.day) months--;
    if (months < 0) return 'not born yet';
    final y = months ~/ 12, m = months % 12;
    if (y == 0) return '$m month${m == 1 ? '' : 's'}';
    return '$y year${y == 1 ? '' : 's'}${m == 0 ? '' : ' $m month${m == 1 ? '' : 's'}'}';
  }
}
