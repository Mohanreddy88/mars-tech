import 'dart:async';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_picker/image_picker.dart' show ImagePicker, ImageSource;

import '../../../core/network/api_exception.dart';
import '../../../core/utils/phone.dart';
import '../data/gate.dart';
import '../data/school_models.dart' show dateToYmd, ymdToDate;
import 'code_scanner.dart';
import 'homework_widgets.dart' show hwDay;
import 'school_widgets.dart';
import 'setup_widgets.dart';

/// Loads every gate list again.
void refreshGate(WidgetRef ref) {
  ref.invalidate(gateOverviewProvider);
  ref.invalidate(gateMineProvider);
  ref.invalidate(gatePassesProvider);
}

/// Takes a small photo with the camera. A provider, so tests can do without one.
final gateCameraProvider = Provider<Future<Uint8List?> Function(BuildContext context)>((ref) => (context) async {
      try {
        final p = await ImagePicker().pickImage(source: ImageSource.camera, maxWidth: 800, maxHeight: 800, imageQuality: 80);
        return p == null ? null : await p.readAsBytes();
      } catch (_) {
        if (context.mounted) toast(context, 'The camera could not be opened. Allow it in the phone\'s settings.', error: true);
        return null;
      }
    });

String _digits(TextEditingController c) => c.text.replaceAll(RegExp(r'\D'), '');
String? _text(TextEditingController c) => c.text.trim().isEmpty ? null : c.text.trim();

Widget _phoneBox(TextEditingController c, {ValueChanged<String>? onChanged}) => TextField(
      controller: c,
      onChanged: onChanged,
      keyboardType: TextInputType.phone,
      maxLength: phoneMaxLength(true),
      inputFormatters: phoneFormatters(true),
      decoration: phoneDecoration(boxDecoration('Mobile number'), true),
    );

Widget _pick<T>(String label, T? value, Map<T?, String> choices, ValueChanged<T?> onChanged) => DropdownButtonFormField<T?>(
      initialValue: value,
      isExpanded: true,
      decoration: boxDecoration(label),
      items: [for (final c in choices.entries) DropdownMenuItem<T?>(value: c.key, child: Text(c.value, overflow: TextOverflow.ellipsis))],
      onChanged: onChanged,
    );

String _hhmm(TimeOfDay t) => '${t.hour.toString().padLeft(2, '0')}:${t.minute.toString().padLeft(2, '0')}';

class _TimeBox extends StatelessWidget {
  const _TimeBox({required this.label, required this.value, required this.onChanged});
  final String label;
  final String? value;
  final ValueChanged<String?> onChanged;

  @override
  Widget build(BuildContext context) => OutlinedButton.icon(
        icon: const Icon(Icons.schedule),
        label: Text(value == null ? label : '$label: $value'),
        onPressed: () async {
          final t = await showTimePicker(context: context, initialTime: value == null ? TimeOfDay.now() : TimeOfDay(hour: int.parse(value!.substring(0, 2)), minute: int.parse(value!.substring(3))));
          if (t != null) onChanged(_hhmm(t));
        },
      );
}

/// A choice from a long list, opened as a searchable sheet.
class _HostBox extends StatelessWidget {
  const _HostBox({required this.label, required this.hosts, required this.value, required this.empty, required this.onChanged, this.clearable = false});
  final String label;
  final String empty;
  final List<GateHost> hosts;
  final GateHost? value;
  final ValueChanged<GateHost?> onChanged;
  final bool clearable;

  @override
  Widget build(BuildContext context) => InkWell(
        onTap: () async {
          final h = await pickFromList<GateHost>(context, title: label, items: hosts, label: (h) => h.name, subtitle: (h) => h.detail, searchHint: 'Search staff');
          if (h != null) onChanged(h);
        },
        child: InputDecorator(
          decoration: boxDecoration(label).copyWith(
              suffixIcon: clearable && value != null ? IconButton(tooltip: 'Clear', icon: const Icon(Icons.close), onPressed: () => onChanged(null)) : const Icon(Icons.arrow_drop_down)),
          child: Text(value?.name ?? empty, overflow: TextOverflow.ellipsis),
        ),
      );
}

/// The page around a form: boxes, then the error and the button, always on screen.
class _FormPage extends StatelessWidget {
  const _FormPage({required this.title, required this.children, required this.button, required this.onSave, required this.busy, this.error, this.danger = false});
  final String title;
  final List<Widget> children;
  final String button;
  final VoidCallback onSave;
  final bool busy;
  final String? error;
  final bool danger;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return PopScope(
      canPop: !busy,
      child: Scaffold(
        resizeToAvoidBottomInset: false,
        appBar: AppBar(title: Text(title)),
        body: ListView(padding: const EdgeInsets.fromLTRB(16, 16, 16, 24), children: spaced(children)),
        bottomNavigationBar: SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(16, 8, 16, 12 + MediaQuery.viewInsetsOf(context).bottom),
            child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              if (error != null) Padding(padding: const EdgeInsets.only(bottom: 8), child: Text(error!, style: TextStyle(color: scheme.error))),
              FilledButton(
                style: danger ? FilledButton.styleFrom(backgroundColor: scheme.error, foregroundColor: scheme.onError) : null,
                onPressed: busy ? null : onSave,
                child: Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: busy ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : Text(button)),
              ),
            ]),
          ),
        ),
      ),
    );
  }
}

class _Notice extends StatelessWidget {
  const _Notice(this.text, {this.bad = false});
  final String text;
  final bool bad;
  @override
  Widget build(BuildContext context) => Container(
        width: double.infinity,
        padding: const EdgeInsets.all(12),
        decoration: BoxDecoration(color: bad ? const Color(0xFFFEE2E2) : const Color(0xFFE0F2FE), borderRadius: BorderRadius.circular(12)),
        child: Text(text, style: TextStyle(color: bad ? const Color(0xFF991B1B) : const Color(0xFF075985), fontWeight: bad ? FontWeight.w700 : null)),
      );
}

/// A visitor at the gate now, or announced for a day ([later]). A known number fills in who it is. Without [hosts] it is a staff
/// member's own visitor. [visit] = already on the list: only what the gate adds is asked.
class GateVisitorForm extends ConsumerStatefulWidget {
  const GateVisitorForm({super.key, required this.today, required this.purposes, this.hosts, this.branches = const [], this.later = false, this.visit, this.approval = false, this.photoRequired = false});
  final String today;
  final List<String> purposes;
  final List<GateHost>? hosts;
  final List<GateBranch> branches;
  final bool later;
  final GateVisit? visit;
  final bool approval;
  final bool photoRequired;

  @override
  ConsumerState<GateVisitorForm> createState() => _GateVisitorFormState();
}

class _GateVisitorFormState extends ConsumerState<GateVisitorForm> {
  final _phone = TextEditingController(), _name = TextEditingController(), _from = TextEditingController(), _vehicle = TextEditingController(), _card = TextEditingController(), _note = TextEditingController();
  late final _people = TextEditingController(text: '${_visit?.people ?? 1}');

  /// Becomes set when the typed number has an appointment today.
  late GateVisit? _visit = widget.visit;
  late String _purpose = widget.purposes.contains('Meeting') ? 'Meeting' : widget.purposes.firstOrNull ?? '';
  GateHost? _host;
  int? _child;
  int? _branch;
  late String _date = widget.today;
  String? _time;
  Uint8List? _photo;
  GatePerson? _known;
  bool _typed = false;
  bool _busy = false;
  String? _error;
  final _key = gateKey();

  @override
  void initState() {
    super.initState();
    _vehicle.text = _visit?.vehicleNo ?? '';
    if (_visit != null) _look(_visit!.phone);
  }

  @override
  void dispose() {
    for (final c in [_phone, _name, _from, _vehicle, _card, _note, _people]) {
      c.dispose();
    }
    super.dispose();
  }

  void _phoneTyped(String _) {
    if (_known != null) setState(() => _known = null);
    final d = _digits(_phone);
    // Only the gate may look up whose number it is
    if (widget.hosts != null && d.length == 10) _look(d);
  }

  Future<void> _look(String phone) async {
    final GatePerson p;
    try {
      p = await ref.read(gateRepositoryProvider).person(phone);
    } catch (_) {
      return;   // the form works without it
    }
    if (!mounted || (_visit == null && _digits(_phone) != phone)) return;
    setState(() {
      _known = p;
      if (_visit != null) return;
      if (p.expected != null && !widget.later && p.blocked == null) {
        _visit = p.expected;
        _people.text = '${p.expected!.people}';
        return;
      }
      if (p.name != null && !_typed) _name.text = p.name!;
      if (_from.text.isEmpty) _from.text = p.from ?? '';
      if (_vehicle.text.isEmpty) _vehicle.text = p.vehicleNo ?? '';
      _child = p.children.length == 1 ? p.children.first.id : null;
    });
  }

  bool get _blocked => _known?.blocked != null;
  bool get _needPhoto => widget.photoRequired && !widget.later && !_blocked && _photo == null && !(_visit?.hasPhoto ?? false);

  String? _missing() {
    if (_visit == null) {
      if (_digits(_phone).length != 10) return 'Enter the 10-digit mobile number.';
      if (_name.text.trim().isEmpty) return 'Enter the visitor\'s name.';
      if (widget.branches.isNotEmpty && _branch == null) return 'Choose the branch.';
    }
    return _needPhoto ? 'Take a photo of the visitor first.' : null;
  }

  Future<void> _save() async {
    final wrong = _missing();
    setState(() => _error = wrong);
    if (wrong != null) return;
    setState(() => _busy = true);
    final repo = ref.read(gateRepositoryProvider);
    final at = {'people': int.tryParse(_people.text) ?? 1, 'vehicleNo': _text(_vehicle), 'cardNo': _text(_card)};
    final all = {
      ...at, 'key': _key, 'phone': _digits(_phone), 'name': _name.text.trim(), 'purpose': _purpose, 'from': _text(_from), 'note': _text(_note),
      'hostId': _host?.id, 'studentId': _child, 'branchId': _branch,
    };
    try {
      final v = _visit != null
          ? await repo.letIn(_visit!.id, at, _photo)
          : widget.later
              ? await repo.announce({...all, 'date': _date, 'time': _time})
              : await repo.arrive(all, _photo);
      if (!mounted) return;
      toast(context, switch (v.status) {
        'Inside' => '${v.name} is inside.',
        'Waiting' => '${v.host} is asked.',
        'Expected' => '${v.name} is on the list.',
        'Blocked' => 'Written down. The office is told.',
        _ => 'Saved.',
      });
      setState(() => _busy = false);
      Navigator.of(context).pop();
    } catch (e) {
      if (mounted) setState(() { _busy = false; _error = ApiException.from(e).message; });
    }
  }

  @override
  Widget build(BuildContext context) {
    final v = _visit, known = _known, here = !widget.later;
    return _FormPage(
      title: v != null ? 'The visitor has come' : widget.later ? 'Expected visitor' : 'New visitor',
      busy: _busy,
      error: _error,
      danger: _blocked,
      onSave: _save,
      button: v != null
          ? 'Let in'
          : widget.later
              ? 'Save'
              : _blocked
                  ? 'Write down, don\'t let in'
                  : widget.approval && _host != null
                      ? 'Ask ${_host!.name}'
                      : 'Let in',
      children: [
        if (v != null)
          Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(v.name, style: Theme.of(context).textTheme.titleLarge),
            Text('${phoneText(v.phone)}\n${v.purpose}, to meet ${v.host}${v.expectedAt != null ? ' at ${v.expectedAt}' : ''}'),
          ])
        else
          _phoneBox(_phone, onChanged: _phoneTyped),
        if (_blocked) _Notice('This person is blocked. Don\'t let them in.\n${known!.blocked}', bad: true),
        if (!_blocked && known?.inside == true) const _Notice('This person is inside already. Mark the earlier visit as left first.', bad: true),
        if (v == null && !_blocked && known?.name != null)
          _Notice([
            known!.isParent ? 'A parent of the school.' : known.children.isNotEmpty ? 'An approved pick-up person.' : 'Has been here before.',
            if (known.lastVisit != null) 'Last visit ${hwDay(known.lastVisit!)}.',
          ].join(' ')),
        if (v == null) TextField(controller: _name, maxLength: 100, onChanged: (_) => _typed = true, textCapitalization: TextCapitalization.words, decoration: boxDecoration('Name')),
        if (here)
          Row(children: [
            if (_photo != null) ...[ClipRRect(borderRadius: BorderRadius.circular(10), child: Image.memory(_photo!, width: 72, height: 72, fit: BoxFit.cover)), const SizedBox(width: 12)],
            Expanded(
              child: OutlinedButton.icon(
                icon: const Icon(Icons.photo_camera_outlined),
                label: Text(_photo != null ? 'Take it again' : widget.photoRequired ? 'Take a photo' : 'Photo (optional)'),
                onPressed: _busy
                    ? null
                    : () async {
                        final p = await ref.read(gateCameraProvider)(context);
                        if (p != null && mounted) setState(() => _photo = p);
                      },
              ),
            ),
          ]),
        if (widget.later) ...[
          DateField(
            label: 'Day', value: _date, icon: Icons.event_outlined, firstDate: ymdToDate(widget.today), lastDate: ymdToDate(widget.today).add(const Duration(days: 60)),
            onChanged: (d) => setState(() => _date = d ?? dateToYmd(ymdToDate(widget.today))),
          ),
          _TimeBox(label: 'Time (optional)', value: _time, onChanged: (t) => setState(() => _time = t)),
        ],
        if (v == null) ...[
          _pick<String>('Purpose', _purpose, {for (final p in widget.purposes) p: p}, (p) => setState(() => _purpose = p ?? _purpose)),
          if (widget.hosts != null)
            _HostBox(
              label: 'To meet', empty: 'Office', hosts: widget.hosts!, value: _host, clearable: true,
              onChanged: (h) => setState(() { _host = h; if (h?.branchId != null && widget.branches.isNotEmpty) _branch = h!.branchId; }),
            ),
          if (known != null && known.children.isNotEmpty)
            KeyedSubtree(
              key: ValueKey('child$_child'),
              child: _pick<int>('About which child', _child, {null: 'No child', for (final c in known.children) c.id: c.detail.isEmpty ? c.name : '${c.name} (${c.detail})'}, (c) => _child = c),
            ),
          if (widget.branches.isNotEmpty)
            KeyedSubtree(key: ValueKey('branch$_branch'), child: _pick<int>('Branch', _branch, {for (final b in widget.branches) b.id: b.name}, (b) => setState(() => _branch = b))),
          TextField(controller: _from, maxLength: 100, decoration: boxDecoration('Company or place (optional)')),
        ],
        TextField(controller: _people, keyboardType: TextInputType.number, maxLength: 2, inputFormatters: [FilteringTextInputFormatter.digitsOnly], decoration: boxDecoration('How many people')),
        if (here) ...[
          TextField(controller: _vehicle, maxLength: 20, textCapitalization: TextCapitalization.characters, decoration: boxDecoration('Vehicle number (optional)')),
          TextField(controller: _card, maxLength: 20, decoration: boxDecoration('Visitor card number (optional)', helper: 'The school\'s own card. Never an Aadhaar number.')),
        ],
        if (v == null) TextField(controller: _note, maxLength: 300, decoration: boxDecoration('Note (optional)')),
      ],
    );
  }
}

/// A child leaving early (the office and class teachers), or a staff member going out now (the gate).
class GatePassForm extends ConsumerStatefulWidget {
  const GatePassForm({super.key, required this.kind, this.isAdmin = false, this.hosts = const [], this.branches = const []});

  /// Child or Staff.
  final String kind;
  final bool isAdmin;
  final List<GateHost> hosts;
  final List<GateBranch> branches;

  @override
  ConsumerState<GatePassForm> createState() => _GatePassFormState();
}

class _GatePassFormState extends ConsumerState<GatePassForm> {
  final _search = TextEditingController(), _otherName = TextEditingController(), _otherAs = TextEditingController(), _otherPhone = TextEditingController(), _allowedBy = TextEditingController(), _reason = TextEditingController();
  Timer? _typing;
  List<GateChild> _hits = const [];
  GateChild? _child;
  List<Collector>? _people;

  /// The key of someone known; '' = someone else; null = not chosen yet.
  String? _collector;
  GateHost? _staff;
  int? _branch;
  bool _returns = false;
  String? _returnBy;
  bool _busy = false;
  String? _error;
  final _key = gateKey();

  bool get _forChild => widget.kind == 'Child';
  bool get _needBranch => widget.branches.isNotEmpty && _staff != null && _staff!.branchId == null;
  GateRepository get _repo => ref.read(gateRepositoryProvider);

  @override
  void dispose() {
    _typing?.cancel();
    for (final c in [_search, _otherName, _otherAs, _otherPhone, _allowedBy, _reason]) {
      c.dispose();
    }
    super.dispose();
  }

  void _find(String text) {
    _typing?.cancel();
    final q = text.trim();
    if (q.length < 2) {
      setState(() => _hits = const []);
      return;
    }
    _typing = Timer(const Duration(milliseconds: 300), () async {
      try {
        final hits = await _repo.children(q);
        if (mounted && q == _search.text.trim()) setState(() => _hits = hits);
      } catch (e) {
        if (mounted) setState(() => _error = ApiException.from(e).message);
      }
    });
  }

  /// The child's ID card has a line "Adm No: …".
  Future<void> _scan() async {
    final code = await ref.read(codeScannerProvider)(context, 'Scan the ID card');
    final no = RegExp(r'Adm No\s*:\s*(\S+)', caseSensitive: false).firstMatch(code ?? '')?.group(1);
    if (code == null || !mounted) return;
    if (no == null) {
      toast(context, 'This isn\'t a child\'s ID card.', error: true);
      return;
    }
    await attempt(context, () async {
      final hits = await _repo.children(no);
      final one = hits.where((h) => h.detail.toLowerCase().endsWith(' ${no.toLowerCase()}')).firstOrNull ?? (hits.length == 1 ? hits.first : null);
      if (one == null) throw ApiException('No child found that you can make a pass for.');
      if (mounted) await _choose(one);
    });
  }

  Future<void> _choose(GateChild c) async {
    setState(() { _child = c; _people = null; _collector = null; _hits = const []; _search.clear(); _error = null; });
    try {
      final people = await _repo.collectors(c.id);
      if (mounted && _child == c) setState(() => _people = people);
    } catch (e) {
      if (mounted) setState(() { _child = null; _error = ApiException.from(e).message; });
    }
  }

  String? _missing() {
    if (_forChild) {
      if (_child == null) return 'Choose the child.';
      if (_collector == null) return 'Choose who collects the child.';
      if (_collector == '' && (_otherName.text.trim().isEmpty || _digits(_otherPhone).length != 10)) return 'Enter the name and 10-digit mobile number of the person.';
    } else {
      if (_staff == null) return 'Choose the staff member.';
      if (_needBranch && _branch == null) return 'Choose the branch.';
      if (_allowedBy.text.trim().isEmpty) return 'Enter who allowed it.';
    }
    return _reason.text.trim().isEmpty ? 'Enter the reason.' : null;
  }

  Future<void> _save() async {
    final wrong = _missing();
    setState(() => _error = wrong);
    if (wrong != null) return;
    setState(() => _busy = true);
    try {
      final p = await _repo.makePass(widget.kind, {
        'key': _key, 'reason': _reason.text.trim(), 'willReturn': _returns, 'returnBy': _returns ? _returnBy : null,
        if (_forChild) ...{
          'studentId': _child!.id, 'collector': _collector == '' ? null : _collector,
          if (_collector == '') ...{'otherName': _otherName.text.trim(), 'otherPhone': _digits(_otherPhone), 'otherAs': _text(_otherAs)},
        } else ...{'employeeId': _staff!.id, 'branchId': _branch, 'allowedBy': _allowedBy.text.trim()},
      });
      if (!mounted) return;
      toast(context, p.status == 'Pending' ? 'The office is asked.' : p.kind == 'Staff' ? '${p.person} is out.' : 'The pass is ready. The gate sees it now.');
      setState(() => _busy = false);
      Navigator.of(context).pop();
    } catch (e) {
      if (mounted) setState(() { _busy = false; _error = ApiException.from(e).message; });
    }
  }

  @override
  Widget build(BuildContext context) => _FormPage(
        title: _forChild ? 'Child leaves early' : 'Staff member goes out',
        busy: _busy,
        error: _error,
        onSave: _save,
        button: !_forChild ? 'Goes out now' : _collector == '' && !widget.isAdmin ? 'Ask the office' : 'Make the pass',
        children: [
          if (_forChild) ...[
            if (_child == null) ...[
              TextField(
                controller: _search,
                onChanged: _find,
                decoration: boxDecoration('Child: name or admission number', icon: Icons.person_search_outlined)
                    .copyWith(suffixIcon: IconButton(tooltip: 'Scan the ID card', icon: const Icon(Icons.qr_code_scanner), onPressed: _scan)),
              ),
              if (_hits.isNotEmpty) Column(children: [for (final h in _hits) ListTile(dense: true, title: Text(h.name), subtitle: Text(h.detail), onTap: () => _choose(h))]),
            ] else ...[
              Card(
                margin: EdgeInsets.zero,
                child: ListTile(
                  title: Text(_child!.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                  subtitle: Text(_child!.detail),
                  trailing: IconButton(tooltip: 'Another child', icon: const Icon(Icons.close), onPressed: _busy ? null : () => setState(() { _child = null; _people = null; })),
                ),
              ),
              const SectionTitle('Who collects the child'),
              if (_people == null)
                const LinearProgressIndicator()
              else
                RadioGroup<String>(
                  groupValue: _collector,
                  onChanged: (v) => setState(() => _collector = v),
                  child: Column(children: [
                    for (final c in _people!) RadioListTile<String>(value: c.key, title: Text(c.name), subtitle: Text(c.as)),
                    RadioListTile<String>(value: '', title: const Text('Someone else'), subtitle: Text(widget.isAdmin ? 'You allow it' : 'The office must allow it')),
                  ]),
                ),
              if (_collector == '') ...[
                TextField(controller: _otherName, maxLength: 100, textCapitalization: TextCapitalization.words, decoration: boxDecoration('Name of the person')),
                TextField(controller: _otherAs, maxLength: 60, decoration: boxDecoration('Relation to the child', hint: 'For example neighbour')),
                _phoneBox(_otherPhone),
              ],
            ],
          ] else ...[
            _HostBox(label: 'Staff member', empty: 'Choose', hosts: widget.hosts, value: _staff, onChanged: (h) => setState(() => _staff = h)),
            if (_needBranch) _pick<int>('Branch', _branch, {for (final b in widget.branches) b.id: b.name}, (b) => setState(() => _branch = b)),
            TextField(controller: _allowedBy, maxLength: 100, decoration: boxDecoration('Allowed by', hint: 'For example the principal')),
          ],
          TextField(controller: _reason, maxLength: 300, textCapitalization: TextCapitalization.sentences, decoration: boxDecoration('Reason')),
          Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            SwitchListTile(contentPadding: EdgeInsets.zero, title: const Text('Comes back today'), value: _returns, onChanged: (v) => setState(() => _returns = v)),
            if (_returns) _TimeBox(label: 'Back by', value: _returnBy, onChanged: (t) => setState(() => _returnBy = t)),
            if (!_forChild) Text('Attendance and salary don\'t change.', style: Theme.of(context).textTheme.bodySmall),
          ]),
        ],
      );
}

/// The child goes now: the gate checks who has come. Another person on the child's list may collect instead.
class GateOutSheet extends ConsumerStatefulWidget {
  const GateOutSheet({super.key, required this.pass});
  final GatePass pass;

  @override
  ConsumerState<GateOutSheet> createState() => _GateOutSheetState();
}

class _GateOutSheetState extends ConsumerState<GateOutSheet> {
  List<Collector> _others = const [];
  String? _other;
  bool _busy = false;
  GatePass get p => widget.pass;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    try {
      final all = await ref.read(gateRepositoryProvider).collectors(p.studentId!);
      if (mounted) setState(() => _others = [for (final c in all) if (c.name != p.collector) c]);
    } catch (_) {
      // The person on the pass can still collect
    }
  }

  Future<void> _save() async {
    setState(() => _busy = true);
    final who = _other == null ? p.collector : _others.firstWhere((c) => c.key == _other).name;
    final ok = await attempt(context, () => ref.read(gateRepositoryProvider).out(p.id, _other), done: '${p.person} left with $who. The parents are told.');
    if (!mounted) return;
    setState(() => _busy = false);
    if (ok) Navigator.of(context).pop();
  }

  @override
  Widget build(BuildContext context) {
    final pending = p.status == 'Pending';
    return SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(20, 0, 20, 24),
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, mainAxisSize: MainAxisSize.min, children: spaced([
        Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(p.person, style: Theme.of(context).textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w700)),
          Text([if (p.className != null) p.className!, p.reason].join(' · ')),
        ]),
        if (pending)
          const _Notice('The office hasn\'t allowed this person yet. Only someone on the child\'s list can collect now.', bad: true)
        else
          _Notice('Collected by ${p.collector}\n${[p.collectorAs ?? '', if (p.collectorPhone != null) phoneText(p.collectorPhone)].join(' · ')}'),
        if (_others.isNotEmpty)
          _pick<String>('Has someone else come?', _other, {null: pending ? 'Choose' : 'No, ${p.collector} is here', for (final c in _others) c.key: '${c.name} (${c.as})'}, (v) => setState(() => _other = v)),
        FilledButton(
          onPressed: _busy || (pending && _other == null) ? null : _save,
          child: Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: _busy ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : const Text('The child leaves now')),
        ),
      ])),
    );
  }
}
