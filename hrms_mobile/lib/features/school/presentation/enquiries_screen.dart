import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../../core/network/api_exception.dart';
import '../../../core/utils/phone.dart';
import '../../../core/widgets/error_view.dart';
import '../data/enquiry.dart';
import '../data/school_models.dart';
import 'homework_widgets.dart' show hwDay;
import 'school_widgets.dart';
import 'setup_widgets.dart' show boxDecoration;

PillTone _tone(String status) => switch (status) {
      'New' => PillTone.info,
      'Admitted' => PillTone.good,
      'NotJoining' => PillTone.neutral,
      _ => PillTone.warn,
    };

Future<void> _launch(BuildContext context, Uri uri) async {
  final ok = await launchUrl(uri, mode: LaunchMode.externalApplication);
  if (!ok && context.mounted) toast(context, 'Could not open it on this phone', error: true);
}

Future<String?> _pickDay(BuildContext context, String? value, {required String first, required String last}) async {
  final lo = ymdToDate(first), hi = ymdToDate(last);
  var initial = ymdToDate(value ?? (first.compareTo(schoolToday()) > 0 ? first : schoolToday()));
  if (initial.isBefore(lo)) initial = lo;
  if (initial.isAfter(hi)) initial = hi;
  final d = await showDatePicker(context: context, initialDate: initial, firstDate: lo, lastDate: hi);
  return d == null ? null : dateToYmd(d);
}

/// Admission enquiries (admins and the staff the school chose): opens on the parents to call today, late ones first.
class EnquiriesScreen extends ConsumerStatefulWidget {
  const EnquiriesScreen({super.key, this.openId});

  /// From a notification: opens this enquiry.
  final int? openId;

  @override
  ConsumerState<EnquiriesScreen> createState() => _EnquiriesScreenState();
}

class _EnquiriesScreenState extends ConsumerState<EnquiriesScreen> {
  static const _views = {'today': 'Call today', 'open': 'Open', 'all': 'All'};
  String _view = 'today';
  String _q = '';
  Timer? _typing;

  @override
  void initState() {
    super.initState();
    final id = widget.openId;
    if (id != null) WidgetsBinding.instance.addPostFrameCallback((_) => _open(id));
  }

  @override
  void dispose() {
    _typing?.cancel();
    super.dispose();
  }

  Future<void> _open(int id) async {
    await Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => EnquiryScreen(id: id)));
    if (mounted) ref.invalidate(enquiryListProvider);
  }

  Future<void> _add(EnquiryOptions options) async {
    final saved = await Navigator.of(context)
        .push<bool>(MaterialPageRoute(fullscreenDialog: true, builder: (_) => EnquiryEditor(options: options)));
    if (saved == true && mounted) ref.invalidate(enquiryListProvider);
  }

  @override
  Widget build(BuildContext context) {
    final key = (view: _view, q: _q);
    final state = ref.watch(enquiryListProvider(key));
    final options = ref.watch(enquiryOptionsProvider).valueOrNull;
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    final counts = state.valueOrNull;

    return Scaffold(
      appBar: AppBar(title: const Text('Enquiries')),
      floatingActionButton: options == null
          ? null
          : FloatingActionButton.extended(onPressed: () => _add(options), icon: const Icon(Icons.add), label: const Text('New enquiry')),
      body: Column(children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 4),
          child: TextField(
            decoration: boxDecoration('Parent, child or mobile', icon: Icons.search),
            onChanged: (v) {
              _typing?.cancel();
              _typing = Timer(const Duration(milliseconds: 400), () => setState(() => _q = v.trim()));
            },
          ),
        ),
        if (_q.isEmpty)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 16),
            child: Wrap(spacing: 8, children: [
              for (final v in _views.entries)
                ChoiceChip(
                  label: Text(switch (v.key) {
                    'today' when (counts?.toCall ?? 0) > 0 => '${v.value} (${counts!.toCall})',
                    'open' when (counts?.open ?? 0) > 0 => '${v.value} (${counts!.open})',
                    _ => v.value,
                  }),
                  selected: _view == v.key,
                  onSelected: (_) => setState(() => _view = v.key),
                ),
            ]),
          ),
        Expanded(
          child: state.when(
            skipLoadingOnRefresh: true,
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(enquiryListProvider(key))),
            data: (d) => RefreshIndicator(
              onRefresh: () => ref.refresh(enquiryListProvider(key).future),
              child: ListView(
                physics: const AlwaysScrollableScrollPhysics(),
                padding: const EdgeInsets.fromLTRB(12, 8, 12, 96),
                children: [
                  if (d.rows.isEmpty)
                    Padding(
                      padding: const EdgeInsets.symmetric(vertical: 60, horizontal: 24),
                      child: Text(
                        _q.isNotEmpty ? 'Nobody found.' : _view == 'today' ? 'No calls left for today.' : 'No enquiries here.',
                        textAlign: TextAlign.center,
                      ),
                    ),
                  for (final e in d.rows)
                    Card(
                      margin: const EdgeInsets.only(bottom: 8),
                      clipBehavior: Clip.antiAlias,
                      child: InkWell(
                        onTap: () => _open(e.id),
                        child: Padding(
                          padding: const EdgeInsets.fromLTRB(16, 12, 8, 4),
                          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                            Row(children: [
                              Expanded(child: Text(e.parentName, style: theme.textTheme.titleSmall?.copyWith(fontWeight: FontWeight.w700))),
                              Pill(enquiryStatusLabel(e.status), tone: _tone(e.status)),
                              const SizedBox(width: 8),
                            ]),
                            Text([e.classWanted, if (e.childName != null) e.childName!, if (e.branchName != null) e.branchName!].join(' · '), style: muted),
                            if ((e.lastNote ?? e.notes) != null)
                              Padding(padding: const EdgeInsets.only(top: 4), child: Text(e.lastNote ?? e.notes!, maxLines: 2, overflow: TextOverflow.ellipsis)),
                            Row(children: [
                              Expanded(
                                child: Text(
                                  e.nextDate == null
                                      ? 'Asked ${hwDay(e.enquiredOn)}'
                                      : e.late
                                          ? 'Late: ${hwDay(e.nextDate!)}'
                                          : e.nextDate == d.today
                                              ? 'Call today'
                                              : 'Call ${hwDay(e.nextDate!)}',
                                  style: e.late ? muted?.copyWith(color: theme.colorScheme.error, fontWeight: FontWeight.w700) : muted,
                                ),
                              ),
                              IconButton(onPressed: () => _launch(context, e.callUri), icon: const Icon(Icons.call_outlined), tooltip: 'Call'),
                              IconButton(
                                onPressed: () => _launch(context, e.whatsAppUri),
                                icon: const Icon(Icons.chat_outlined, color: Color(0xFF15803D)),
                                tooltip: 'WhatsApp',
                              ),
                            ]),
                          ]),
                        ),
                      ),
                    ),
                  if (d.more) Text('Only the first ${d.rows.length} are shown. Search for the others.', style: muted, textAlign: TextAlign.center),
                ],
              ),
            ),
          ),
        ),
      ]),
    );
  }
}

/// One enquiry: call, WhatsApp, the line to write afterwards, and the history.
class EnquiryScreen extends ConsumerStatefulWidget {
  const EnquiryScreen({super.key, required this.id});
  final int id;

  @override
  ConsumerState<EnquiryScreen> createState() => _EnquiryScreenState();
}

class _EnquiryScreenState extends ConsumerState<EnquiryScreen> {
  final _note = TextEditingController();
  String? _status; // null = as it is now
  String? _next;
  String? _reason;
  bool _saving = false;
  String? _error;

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  Future<void> _save(String status, String? next) async {
    final note = _note.text.trim();
    final not = status == 'NotJoining';
    final problem = not
        ? (_reason == null ? 'Choose why they are not joining.' : _reason == 'Other' && note.isEmpty ? 'Write the reason.' : null)
        : note.isEmpty
            ? 'Write what was said, in one line.'
            : next == null
                ? 'Choose when to call next.'
                : null;
    setState(() => _error = problem);
    if (problem != null) return;
    setState(() => _saving = true);
    try {
      await ref.read(enquiryRepositoryProvider).followUp(widget.id, status: status, note: note, nextDate: not ? null : next, reason: not ? _reason : null);
      if (!mounted) return;
      toast(context, 'Saved');
      Navigator.pop(context);
    } catch (e) {
      if (mounted) setState(() => _error = ApiException.from(e).message);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _edit(EnquiryOptions options, Enquiry e) async {
    final saved = await Navigator.of(context)
        .push<bool>(MaterialPageRoute(fullscreenDialog: true, builder: (_) => EnquiryEditor(options: options, enquiry: e)));
    if (saved == true && mounted) ref.invalidate(enquiryProvider(widget.id));
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(enquiryProvider(widget.id));
    final options = ref.watch(enquiryOptionsProvider).valueOrNull;
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    final loaded = state.valueOrNull?.enquiry;
    return Scaffold(
      appBar: AppBar(title: const Text('Enquiry'), actions: [
        if (loaded != null && options != null)
          IconButton(onPressed: () => _edit(options, loaded), icon: const Icon(Icons.edit_outlined), tooltip: 'Edit'),
      ]),
      body: state.when(
        skipLoadingOnRefresh: true,
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(enquiryProvider(widget.id))),
        data: (d) {
          final e = d.enquiry;
          final status = _status ?? (e.status == 'Visited' ? 'Visited' : 'FollowingUp');
          final next = _next ?? options?.nextCall;
          Widget fact(String label, String? value) => value == null
              ? const SizedBox.shrink()
              : Padding(
                  padding: const EdgeInsets.only(bottom: 4),
                  child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    SizedBox(width: 120, child: Text(label, style: muted)),
                    Expanded(child: Text(value)),
                  ]),
                );
          return ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 24), children: [
            Row(children: [
              Expanded(child: Text(e.parentName, style: theme.textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w700))),
              Pill(enquiryStatusLabel(e.status), tone: _tone(e.status)),
            ]),
            Text('${e.relation} · ${phoneText(e.mobile)}'),
            const SizedBox(height: 8),
            Row(children: [
              Expanded(child: FilledButton.icon(onPressed: () => _launch(context, e.callUri), icon: const Icon(Icons.call), label: const Text('Call'))),
              const SizedBox(width: 12),
              Expanded(
                child: OutlinedButton.icon(
                    onPressed: () => _launch(context, e.whatsAppUri), icon: const Icon(Icons.chat_outlined), label: const Text('WhatsApp')),
              ),
            ]),
            const SizedBox(height: 16),
            fact('Class wanted', '${e.classWanted} (${e.forYear})'),
            fact('Child', e.childName),
            fact('Date of birth', e.dateOfBirth?.split('-').reversed.join('-')),
            fact('Present school', e.presentSchool),
            fact('How they heard', e.source ?? (e.online ? 'Online form' : null)),
            fact('Handled by', e.handledByName ?? 'Nobody yet'),
            fact('Branch', e.branchName),
            fact('Next call', e.nextDate == null ? null : '${hwDay(e.nextDate!)}${e.late ? ' (late)' : ''}'),
            fact('Notes', e.notes),
            if (!e.admitted && d.children.isNotEmpty) fact('In the school', d.children.join('\n')),
            if (!e.admitted) ...[
              const SizedBox(height: 12),
              Text(e.status == 'NotJoining' ? 'They came back? Write it here' : 'After the call or visit',
                  style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
              if (_error != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text(_error!, style: TextStyle(color: theme.colorScheme.error))),
              const SizedBox(height: 6),
              Wrap(spacing: 8, children: [
                for (final o in const {'FollowingUp': 'Still talking', 'Visited': 'Visited the school', 'NotJoining': 'Not joining'}.entries)
                  if (o.key != 'NotJoining' || e.status != 'NotJoining')
                    ChoiceChip(label: Text(o.value), selected: status == o.key, onSelected: _saving ? null : (_) => setState(() => _status = o.key)),
              ]),
              const SizedBox(height: 8),
              if (status == 'NotJoining') ...[
                DropdownButtonFormField<String>(
                  value: _reason,
                  isExpanded: true,
                  decoration: boxDecoration('Why?'),
                  items: [for (final r in options?.reasons ?? const <String>[]) DropdownMenuItem(value: r, child: Text(r))],
                  onChanged: (v) => setState(() => _reason = v),
                ),
                const SizedBox(height: 12),
              ],
              TextField(controller: _note, maxLength: 500, textCapitalization: TextCapitalization.sentences,
                  decoration: boxDecoration(status == 'NotJoining' ? 'Note (optional)' : 'What was said')),
              if (status != 'NotJoining') ...[
                const SizedBox(height: 12),
                OutlinedButton.icon(
                  onPressed: options == null
                      ? null
                      : () async {
                          final day = await _pickDay(context, next, first: options.today, last: addDays(options.today, 365));
                          if (day != null && mounted) setState(() => _next = day);
                        },
                  icon: const Icon(Icons.event_outlined),
                  label: Text(next == null ? 'Next call' : 'Next call: ${hwDay(next)}'),
                ),
              ],
              const SizedBox(height: 12),
              FilledButton(onPressed: _saving ? null : () => _save(status, next), child: Text(_saving ? 'Saving…' : 'Save')),
              const SizedBox(height: 4),
              Text('To admit the child, open this enquiry on the web and press Admit.', style: muted),
            ],
            const SizedBox(height: 16),
            Text('History', style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
            for (final h in d.history)
              ListTile(
                contentPadding: EdgeInsets.zero,
                title: Text(h.note),
                subtitle: Text('${hwDay(h.at.substring(0, 10))}, ${h.at.substring(11)} · ${h.byName}${h.nextDate == null ? '' : ' · next call ${hwDay(h.nextDate!)}'}'),
              ),
            ListTile(
              contentPadding: EdgeInsets.zero,
              title: Text(e.online ? 'Sent on the online form' : 'Added by ${e.createdByName}'),
              subtitle: Text(hwDay(e.enquiredOn)),
            ),
          ]);
        },
      ),
    );
  }
}

/// New enquiry (name, mobile and class are enough), or its details corrected.
class EnquiryEditor extends ConsumerStatefulWidget {
  const EnquiryEditor({super.key, required this.options, this.enquiry});
  final EnquiryOptions options;
  final Enquiry? enquiry;

  @override
  ConsumerState<EnquiryEditor> createState() => _EnquiryEditorState();
}

class _EnquiryEditorState extends ConsumerState<EnquiryEditor> {
  late final Enquiry? e = widget.enquiry;
  late final EnquiryOptions o = widget.options;
  late final _name = TextEditingController(text: e?.parentName);
  late final _mobile = TextEditingController(text: phoneText(e?.mobile));
  late final _child = TextEditingController(text: e?.childName);
  late final _school = TextEditingController(text: e?.presentSchool);
  late final _notes = TextEditingController(text: e?.notes);
  late String _relation = e?.relation ?? 'Father';
  late int? _branch = e?.branchId;
  late String? _class = e?.classWanted;
  late String _year = e?.forYear ?? o.usualYear;
  late String? _dob = e?.dateOfBirth;
  late String? _source = e?.source;
  late int? _by = e == null ? (o.people.any((p) => p.userId == o.me) ? o.me : null) : e!.handledByUserId;
  late String _next = o.nextCall;
  List<String> _known = const [];
  String _checked = '';
  bool _saving = false;
  String? _error;

  /// Another country's number was saved from the web: shown and sent as it is.
  late final bool _foreign = e != null && !e!.mobile.startsWith('+91');

  @override
  void dispose() {
    for (final c in [_name, _mobile, _child, _school, _notes]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _check(String text) async {
    final d = text.replaceAll(RegExp(r'\D'), '');
    if (_foreign || d.length != 10) {
      if (_known.isNotEmpty) setState(() => _known = const []);
      _checked = '';
      return;
    }
    if (d == _checked) return;
    _checked = d;
    try {
      final known = await ref.read(enquiryRepositoryProvider).check(d, e?.id);
      if (mounted && _checked == d) setState(() => _known = known);
    } catch (_) {
      // Only a hint: saving still works
    }
  }

  Future<void> _save() async {
    final digits = _mobile.text.replaceAll(RegExp(r'\D'), '');
    final problem = _name.text.trim().length < 2
        ? 'Enter the parent\'s name.'
        : !_foreign && digits.length != 10
            ? 'Enter the 10-digit mobile number.'
            : o.branches.isNotEmpty && _branch == null
                ? 'Choose the branch.'
                : _class == null
                    ? 'Choose the class.'
                    : null;
    setState(() => _error = problem);
    if (problem != null) return;
    setState(() => _saving = true);
    String? text(TextEditingController c) => c.text.trim().isEmpty ? null : c.text.trim();
    try {
      await ref.read(enquiryRepositoryProvider).save(e?.id, {
        'parentName': _name.text.trim(), 'relation': _relation, 'mobile': _foreign ? e!.mobile : digits, 'branchId': _branch,
        'classWanted': _class, 'forYear': _year, 'childName': text(_child), 'dateOfBirth': _dob, 'presentSchool': text(_school),
        'source': _source, 'notes': text(_notes), 'handledByUserId': _by, if (e == null) 'nextDate': _next,
      });
      if (!mounted) return;
      toast(context, 'Enquiry saved');
      Navigator.pop(context, true);
    } catch (err) {
      if (mounted) setState(() => _error = ApiException.from(err).message);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final classes = o.classesFor(_branch);
    if (_class != null && !classes.contains(_class) && _class == e?.classWanted) classes.insert(0, _class!);
    final people = o.peopleFor(_branch);
    const gap = SizedBox(height: 12);
    Widget pick<T>(String label, T? value, Map<T, String> items, void Function(T?) onChanged) => DropdownButtonFormField<T>(
          key: ValueKey('$label|$value|${items.length}'),
          value: value,
          isExpanded: true,
          decoration: boxDecoration(label),
          items: [for (final i in items.entries) DropdownMenuItem(value: i.key, child: Text(i.value, overflow: TextOverflow.ellipsis))],
          onChanged: _saving ? null : (v) => setState(() => onChanged(v)),
        );
    return Scaffold(
      appBar: AppBar(title: Text(e == null ? 'New enquiry' : 'Edit enquiry')),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 24), children: [
        if (_error != null) Padding(padding: const EdgeInsets.only(bottom: 12), child: Text(_error!, style: TextStyle(color: theme.colorScheme.error))),
        TextField(controller: _name, maxLength: 150, textCapitalization: TextCapitalization.words, decoration: boxDecoration('Parent\'s name')),
        gap,
        pick<String>('Relation to the child', _relation, {for (final r in o.relations) r: r}, (v) => _relation = v ?? _relation),
        gap,
        TextField(
          controller: _mobile,
          enabled: !_foreign,
          keyboardType: TextInputType.phone,
          maxLength: phoneMaxLength(!_foreign),
          inputFormatters: phoneFormatters(!_foreign),
          decoration: phoneDecoration(boxDecoration('Mobile number'), !_foreign),
          onChanged: _check,
        ),
        if (_known.isNotEmpty)
          Card(
            color: const Color(0xFFFFFBEB),
            child: Padding(
              padding: const EdgeInsets.all(12),
              child: Text('This mobile number is already here.\n${_known.join('\n')}', style: const TextStyle(color: Color(0xFF92400E))),
            ),
          ),
        gap,
        if (o.branches.isNotEmpty) ...[
          pick<int>('Branch', _branch, {for (final b in o.branches) b.id: b.name}, (v) {
            _branch = v;
            if (!o.classesFor(v).contains(_class)) _class = null;
            if (!o.peopleFor(v).any((p) => p.userId == _by)) _by = null;
          }),
          gap,
        ],
        pick<String>('Class wanted', _class, {for (final c in classes) c: c}, (v) => _class = v),
        gap,
        if (e == null) ...[
          OutlinedButton.icon(
            onPressed: () async {
              final day = await _pickDay(context, _next, first: o.today, last: addDays(o.today, 365));
              if (day != null && mounted) setState(() => _next = day);
            },
            icon: const Icon(Icons.event_outlined),
            label: Text('Call on ${hwDay(_next)}'),
          ),
          gap,
        ],
        Text('Optional', style: theme.textTheme.labelLarge),
        gap,
        TextField(controller: _child, maxLength: 150, textCapitalization: TextCapitalization.words, decoration: boxDecoration('Child\'s name')),
        gap,
        OutlinedButton.icon(
          onPressed: () async {
            final day = await _pickDay(context, _dob, first: addDays(o.today, -365 * 25), last: o.today);
            if (day != null && mounted) setState(() => _dob = day);
          },
          icon: const Icon(Icons.cake_outlined),
          label: Text(_dob == null ? 'Date of birth' : 'Born ${_dob!.split('-').reversed.join('-')}'),
        ),
        gap,
        TextField(controller: _school, maxLength: 200, decoration: boxDecoration('Present school')),
        gap,
        pick<String?>('How they heard about the school', _source, {null: 'Not asked', for (final s in o.sources) s: s}, (v) => _source = v),
        gap,
        pick<int?>(
            'Handled by',
            _by,
            {
              null: 'Nobody yet',
              if (_by != null && !people.any((p) => p.userId == _by)) _by: e?.handledByName ?? 'Someone else',
              for (final p in people) p.userId: p.userId == o.me ? '${p.name} (me)' : p.name,
            },
            (v) => _by = v),
        gap,
        pick<String>('Admission for', _year, {for (final y in {_year, ...o.years}) y: y}, (v) => _year = v ?? _year),
        gap,
        TextField(controller: _notes, maxLength: 1000, minLines: 2, maxLines: 4, decoration: boxDecoration('Notes')),
        const SizedBox(height: 16),
        FilledButton(onPressed: _saving ? null : _save, child: Text(_saving ? 'Saving…' : 'Save')),
      ]),
    );
  }
}
