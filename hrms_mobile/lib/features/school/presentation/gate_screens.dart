import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/widgets/error_view.dart';
import '../data/gate.dart';
import '../data/school_repository.dart';
import 'code_scanner.dart';
import 'gate_forms.dart';
import 'homework_widgets.dart' show hwDay;
import 'school_widgets.dart';
import 'setup_widgets.dart';

const _visitWords = {'Waiting': 'Waiting for an answer', 'Wait': 'Please wait', 'Approved': 'Send in', 'Refused': 'Can\'t meet', 'Blocked': 'Blocked', 'Inside': 'Inside', 'Left': 'Left', 'Cancelled': 'Cancelled', 'Expected': 'Expected'};
const _passWords = {'Pending': 'Waiting for the office', 'Approved': 'Ready', 'Refused': 'Not allowed', 'Out': 'Left', 'Back': 'Back', 'Cancelled': 'Cancelled'};
PillTone _tone(String status) => switch (status) {
      'Approved' || 'Inside' || 'Back' => PillTone.good,
      'Refused' || 'Blocked' => PillTone.bad,
      'Waiting' || 'Wait' || 'Pending' => PillTone.warn,
      'Out' || 'Expected' => PillTone.info,
      _ => PillTone.neutral,
    };
String _line(List<String?> parts) => [for (final p in parts) if (p != null && p.isNotEmpty) p].join(' · ');

/// Runs [action], says [done], and always loads the lists again: someone else may have been quicker.
Future<bool> _do(BuildContext context, WidgetRef ref, Future<void> Function() action, [String? done]) async {
  final ok = await attempt(context, action, done: done);
  if (context.mounted) refreshGate(ref);
  return ok;
}

/// Asks for a short text. Null = closed.
Future<String?> _askText(BuildContext context, {required String title, required String label, required String button, bool needed = false}) {
  final text = TextEditingController();
  return showDialog<String>(
    context: context,
    builder: (context) => StatefulBuilder(
      builder: (context, set) => AlertDialog(
        title: Text(title),
        content: TextField(controller: text, maxLength: 200, autofocus: needed, onChanged: (_) => set(() {}), decoration: boxDecoration(label)),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
          FilledButton(onPressed: needed && text.text.trim().isEmpty ? null : () => Navigator.pop(context, text.text.trim()), child: Text(button)),
        ],
      ),
    ),
  );
}

Future<bool> _sure(BuildContext context, String title, String text, String yes) async =>
    await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(title),
        content: Text(text),
        actions: [TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('No')), FilledButton(onPressed: () => Navigator.pop(context, true), child: Text(yes))],
      ),
    ) ==
    true;

/// Loads again while the page is open, so an answer or a new visitor shows by itself.
mixin _Poll<T extends ConsumerStatefulWidget> on ConsumerState<T> {
  Timer? _poll;
  @override
  void initState() {
    super.initState();
    _poll = Timer.periodic(const Duration(seconds: 15), (_) {
      // Not while a form lies on top or the phone is in the pocket
      if (mounted && (ModalRoute.of(context)?.isCurrent ?? true) && WidgetsBinding.instance.lifecycleState != AppLifecycleState.paused) refreshGate(ref);
    });
  }

  @override
  void dispose() {
    _poll?.cancel();
    super.dispose();
  }
}

/// One card: photo, name, status, a few lines and the buttons.
class _Card extends StatelessWidget {
  const _Card({required this.title, this.photoOf, this.status, this.words = const {}, required this.lines, this.buttons = const []});
  final String title;
  final int? photoOf;
  final String? status;
  final Map<String, String> words;
  final List<String> lines;
  final List<Widget> buttons;

  @override
  Widget build(BuildContext context) => Card(
        child: Padding(
          padding: const EdgeInsets.all(14),
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
              if (photoOf != null) ...[ProtectedPhoto(provider: gatePhotoProvider(photoOf!), size: 52), const SizedBox(width: 12)],
              Expanded(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Wrap(spacing: 8, runSpacing: 4, crossAxisAlignment: WrapCrossAlignment.center, children: [
                    Text(title, style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w700)),
                    if (status != null) Pill(words[status] ?? status!, tone: _tone(status!)),
                  ]),
                  for (final (i, l) in lines.where((l) => l.isNotEmpty).indexed)
                    Padding(padding: const EdgeInsets.only(top: 3), child: Text(l, style: i == 0 ? null : Theme.of(context).textTheme.bodySmall)),
                ]),
              ),
            ]),
            if (buttons.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 10), child: Wrap(spacing: 8, runSpacing: 4, children: buttons)),
          ]),
        ),
      );
}

class _None extends StatelessWidget {
  const _None(this.text);
  final String text;
  @override
  Widget build(BuildContext context) => Padding(padding: const EdgeInsets.symmetric(vertical: 14, horizontal: 4), child: Text(text));
}

/// The gate: visitors coming and leaving, children leaving early, staff going out. Blocked people, reports and settings are on the website.
class GateScreen extends ConsumerStatefulWidget {
  const GateScreen({super.key, this.tab = 0});

  /// 0 at the gate, 1 inside, 2 going out.
  final int tab;

  @override
  ConsumerState<GateScreen> createState() => _GateScreenState();
}

class _GateScreenState extends ConsumerState<GateScreen> with _Poll {
  bool _busy = false;
  GateRepository get _repo => ref.read(gateRepositoryProvider);

  Future<bool> _run(Future<void> Function() action, [String? done]) async {
    if (_busy) return false;
    setState(() => _busy = true);
    final ok = await _do(context, ref, action, done);
    if (mounted) setState(() => _busy = false);
    return ok;
  }

  Future<void> _visitor(GateOverview o, {bool later = false, GateVisit? visit}) async {
    await Navigator.of(context).push(MaterialPageRoute<void>(
        builder: (_) => GateVisitorForm(today: o.today, purposes: o.purposes, hosts: o.hosts, branches: o.branches, later: later, visit: visit, approval: o.approval, photoRequired: o.photoRequired)));
    if (mounted) refreshGate(ref);
  }

  Future<void> _newPass(GateOverview o, String kind) async {
    await Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => GatePassForm(kind: kind, isAdmin: o.isAdmin, hosts: o.hosts, branches: o.branches)));
    if (mounted) refreshGate(ref);
  }

  Future<void> _letIn(GateOverview o, GateVisit v) async {
    if (v.status == 'Blocked' && !await _sure(context, '${v.name} is blocked', '${v.answer}. Let them in anyway?', 'Let in')) return;
    if (!mounted) return;
    if (o.photoRequired && !v.hasPhoto) return _visitor(o, visit: v);
    await _run(() => _repo.letIn(v.id), '${v.name} is inside.');
  }

  Future<void> _childLeaves(GatePass p) async {
    await showModalBottomSheet<void>(context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true, builder: (_) => GateOutSheet(pass: p));
    if (mounted) refreshGate(ref);
  }

  /// A scanned pass of someone inside signs them out at once; everything else opens.
  Future<void> _scan(GateOverview o) async {
    final code = await ref.read(codeScannerProvider)(context, 'Scan a pass or ID card');
    if (code == null || !mounted) return;
    ({GateVisit? visit, GatePass? pass})? r;
    if (!await _run(() async => r = await _repo.scan(code)) || !mounted) return;
    final (v, p) = (r!.visit, r!.pass);
    if (v != null) {
      switch (v.status) {
        case 'Inside':
          await _run(() => _repo.left(v.id), '${v.name} has left.');
        case 'Expected':
          await _visitor(o, visit: v);
        case 'Approved':
          await _letIn(o, v);
        default:
          toast(context, '${v.name}: ${_visitWords[v.status]}.');
      }
    } else if (p != null) {
      if (p.isOpen) {
        await _childLeaves(p);
      } else if (p.status == 'Out' && p.willReturn) {
        await _run(() => _repo.back(p.id), '${p.person} is back.');
      } else {
        toast(context, '${p.person}: this pass is finished.');
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final data = ref.watch(gateOverviewProvider), o = data.valueOrNull;
    String count(String name, int? n) => n == null || n == 0 ? name : '$name ($n)';
    return DefaultTabController(
      length: 3,
      initialIndex: widget.tab,
      child: Scaffold(
        appBar: AppBar(
          title: const Text('Visitors & Gate'),
          actions: [IconButton(tooltip: 'Scan a pass', icon: const Icon(Icons.qr_code_scanner), onPressed: o == null || _busy ? null : () => _scan(o))],
          bottom: TabBar(tabs: [
            Tab(text: count('At the gate', o?.atGate.length)),
            Tab(text: count('Inside', o?.inside.length)),
            Tab(text: count('Going out', o == null ? null : o.passes.length + o.outNow.length)),
          ]),
        ),
        body: data.when(
          skipLoadingOnRefresh: true,
          skipLoadingOnReload: true,
          skipError: true,
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(gateOverviewProvider)),
          data: (o) => Column(children: [
            if (_busy) const LinearProgressIndicator(),
            Expanded(child: TabBarView(children: [_page(_atGate(o)), _page(_inside(o)), _page(_goingOut(o))])),
          ]),
        ),
      ),
    );
  }

  Widget _page(List<Widget> children) => RefreshIndicator(
      onRefresh: () => ref.refresh(gateOverviewProvider.future), child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(12, 14, 12, 32), children: children));

  List<Widget> _atGate(GateOverview o) => [
        FilledButton.icon(onPressed: () => _visitor(o), icon: const Icon(Icons.person_add_alt), label: const Padding(padding: EdgeInsets.symmetric(vertical: 8), child: Text('New visitor'))),
        const SizedBox(height: 8),
        if (o.atGate.isEmpty) const _None('Nobody is waiting at the gate.'),
        for (final v in o.atGate)
          _Card(
            title: v.name,
            photoOf: v.hasPhoto ? v.id : null,
            status: v.status,
            words: _visitWords,
            lines: [
              '${v.purpose}, to meet ${v.host}${v.child != null ? ', about ${v.child}' : ''}',
              _line([phoneText(v.phone), 'since ${v.arrivedAt}', if (v.people > 1) '${v.people} people']),
              if (v.answer != null) v.status == 'Blocked' ? 'Blocked because: ${v.answer}' : '${v.answeredBy}: ${v.answer}',
            ],
            buttons: [
              if (v.status == 'Approved')
                FilledButton(onPressed: _busy ? null : () => _letIn(o, v), child: const Text('Let in'))
              else if (o.isAdmin || (v.status != 'Refused' && v.status != 'Blocked'))
                FilledButton.tonal(onPressed: _busy ? null : () => _letIn(o, v), child: Text(v.status == 'Waiting' ? 'Let in without an answer' : 'Let in anyway')),
              OutlinedButton(onPressed: _busy ? null : () => _run(() => _repo.close(v.id), '${v.name} is taken off the list.'), child: Text(v.status == 'Refused' || v.status == 'Blocked' ? 'Sent away' : 'Went away')),
            ],
          ),
        const Padding(padding: EdgeInsets.only(top: 8, bottom: 6), child: SectionTitle('Expected today')),
        if (o.expected.isEmpty) const _None('Nobody is expected.'),
        for (final v in o.expected)
          _Card(
            title: v.expectedAt == null ? v.name : '${v.expectedAt}  ${v.name}',
            lines: ['${v.purpose}, to meet ${v.host}', _line([phoneText(v.phone), v.from])],
            buttons: [
              FilledButton(onPressed: _busy ? null : () => _visitor(o, visit: v), child: const Text('Has come')),
              OutlinedButton(onPressed: _busy ? null : () => _run(() => _repo.cancelExpected(v.id), '${v.name} is taken off the list.'), child: const Text('Not coming')),
            ],
          ),
        Align(alignment: Alignment.centerLeft, child: TextButton.icon(onPressed: () => _visitor(o, later: true), icon: const Icon(Icons.add), label: const Text('Expected visitor'))),
      ];

  List<Widget> _inside(GateOverview o) => [
        if (o.inside.isEmpty) const _None('No visitors inside.'),
        for (final v in o.inside)
          _Card(
            title: v.name,
            photoOf: v.hasPhoto ? v.id : null,
            lines: [
              '${v.purpose}, to meet ${v.host}',
              _line(['In at ${v.inAt}', phoneText(v.phone), if (v.people > 1) '${v.people} people', v.vehicleNo, if (v.cardNo != null) 'card ${v.cardNo}']),
            ],
            buttons: [FilledButton(onPressed: _busy ? null : () => _run(() => _repo.left(v.id), '${v.name} has left.'), child: const Text('Left'))],
          ),
      ];

  List<Widget> _goingOut(GateOverview o) => [
        Wrap(spacing: 8, runSpacing: 4, children: [
          if (o.isAdmin) FilledButton.tonalIcon(onPressed: () => _newPass(o, 'Child'), icon: const Icon(Icons.backpack_outlined), label: const Text('Child leaves early')),
          FilledButton.tonalIcon(onPressed: () => _newPass(o, 'Staff'), icon: const Icon(Icons.logout), label: const Text('Staff member goes out')),
        ]),
        const SizedBox(height: 8),
        if (o.passes.isEmpty && o.outNow.isEmpty) const _None('No open gate passes.'),
        for (final p in o.passes)
          _Card(
            title: p.person,
            status: p.status,
            words: _passWords,
            lines: [_line([p.className, 'with ${p.collector} (${p.collectorAs})']), _line([p.reason, if (p.willReturn) 'comes back${p.returnBy != null ? ' by ${p.returnBy}' : ''}'])],
            buttons: [
              if (p.status == 'Pending' && o.isAdmin) ..._decide(context, ref, p, _busy, _run),
              p.status == 'Approved'
                  ? FilledButton(onPressed: _busy ? null : () => _childLeaves(p), child: const Text('Child leaves'))
                  : OutlinedButton(onPressed: _busy ? null : () => _childLeaves(p), child: const Text('Someone else has come')),
            ],
          ),
        for (final p in o.outNow)
          _Card(
            title: p.person,
            lines: ['Out since ${p.outAt}${p.returnBy != null ? ', back by ${p.returnBy}' : ''}', _line([p.className ?? 'Staff', p.reason])],
            buttons: [FilledButton(onPressed: _busy ? null : () => _run(() => _repo.back(p.id), '${p.person} is back.'), child: const Text('Back'))],
          ),
      ];
}

/// The office allows or refuses a person who isn't on the child's list.
List<Widget> _decide(BuildContext context, WidgetRef ref, GatePass p, bool busy, Future<bool> Function(Future<void> Function(), [String?]) run) {
  final repo = ref.read(gateRepositoryProvider);
  return [
    FilledButton(
      onPressed: busy
          ? null
          : () async {
              if (await _sure(context, 'Allow ${p.collector}?', '${p.collector} (${p.collectorAs}, ${phoneText(p.collectorPhone)}) may collect ${p.person} today. The parents are told when the child leaves.', 'Allow')) {
                await run(() => repo.decide(p.id, true, null), '${p.collector} may collect ${p.person}.');
              }
            },
      child: const Text('Allow'),
    ),
    OutlinedButton(
      onPressed: busy
          ? null
          : () async {
              final why = await _askText(context, title: '${p.collector} may not collect ${p.person}', label: 'Reason', button: 'Refuse', needed: true);
              if (why != null) await run(() => repo.decide(p.id, false, why), 'The pass is refused.');
            },
      child: const Text('Refuse'),
    ),
  ];
}

/// Every staff member: answer for their own visitors and announce them. Class teachers and the office also make gate passes for children.
class MyVisitorsScreen extends ConsumerStatefulWidget {
  const MyVisitorsScreen({super.key, this.passes = false});

  /// Opens on the gate passes.
  final bool passes;

  @override
  ConsumerState<MyVisitorsScreen> createState() => _MyVisitorsScreenState();
}

class _MyVisitorsScreenState extends ConsumerState<MyVisitorsScreen> with _Poll {
  bool _busy = false;
  GateRepository get _repo => ref.read(gateRepositoryProvider);

  Future<bool> _run(Future<void> Function() action, [String? done]) async {
    if (_busy) return false;
    setState(() => _busy = true);
    final ok = await _do(context, ref, action, done);
    if (mounted) setState(() => _busy = false);
    return ok;
  }

  Future<void> _answer(GateVisit v, String answer) async {
    String? note;
    if (answer != 'in') {
      note = await _askText(context, title: answer == 'wait' ? 'Please wait' : 'Can\'t meet ${v.name}', label: 'Message to the gate (optional)', button: 'Send');
      if (note == null) return;
    }
    await _run(() => _repo.answer(v.id, answer, note == null || note.isEmpty ? null : note), 'The gate is told.');
  }

  Future<void> _open(Widget form) async {
    await Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => form));
    if (mounted) refreshGate(ref);
  }

  @override
  Widget build(BuildContext context) {
    final data = ref.watch(gateMineProvider);
    return data.when(
      skipLoadingOnRefresh: true,
      skipLoadingOnReload: true,
      skipError: true,
      loading: () => Scaffold(appBar: AppBar(title: const Text('My visitors')), body: const Center(child: CircularProgressIndicator())),
      error: (e, _) => Scaffold(appBar: AppBar(title: const Text('My visitors')), body: ErrorView(error: e, onRetry: () => ref.invalidate(gateMineProvider))),
      data: (d) => d.passes
          ? DefaultTabController(
              length: 2,
              initialIndex: widget.passes ? 1 : 0,
              child: Scaffold(
                appBar: AppBar(title: const Text('My visitors'), bottom: const TabBar(tabs: [Tab(text: 'Visitors'), Tab(text: 'Gate passes')])),
                body: TabBarView(children: [_visitors(d), _passes(d)]),
              ),
            )
          : Scaffold(appBar: AppBar(title: const Text('My visitors')), body: _visitors(d)),
    );
  }

  Widget _visitors(GateMine d) => RefreshIndicator(
        onRefresh: () => ref.refresh(gateMineProvider.future),
        child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(12, 14, 12, 32), children: [
          if (!d.linked) const _None('Your login isn\'t linked to a staff record, so nobody can be sent to you. Ask the office.'),
          if (d.linked && d.now.isEmpty) const _None('Nobody is waiting for you.'),
          for (final v in d.now)
            _Card(
              title: v.name,
              photoOf: v.hasPhoto ? v.id : null,
              status: v.status,
              words: _visitWords,
              lines: [
                _line([v.purpose, if (v.child != null) 'about ${v.child}', v.from, if (v.people > 1) '${v.people} people']),
                _line([phoneText(v.phone), v.inAt != null ? 'in at ${v.inAt}' : 'at the gate since ${v.arrivedAt}']),
                v.note ?? '',
              ],
              buttons: [
                if (v.status != 'Inside') ...[
                  FilledButton(onPressed: _busy ? null : () => _answer(v, 'in'), child: const Text('Send in')),
                  OutlinedButton(onPressed: _busy ? null : () => _answer(v, 'wait'), child: const Text('Please wait')),
                  OutlinedButton(onPressed: _busy ? null : () => _answer(v, 'no'), child: const Text('Can\'t meet')),
                ],
              ],
            ),
          if (d.linked) ...[
            const Padding(padding: EdgeInsets.only(top: 8, bottom: 6), child: SectionTitle('Expected')),
            for (final v in d.expected)
              _Card(
                title: v.name,
                lines: ['${hwDay(v.date)}${v.expectedAt != null ? ' at ${v.expectedAt}' : ''}', _line([v.purpose, phoneText(v.phone)])],
                buttons: [OutlinedButton(onPressed: _busy ? null : () => _run(() => _repo.cancelExpected(v.id), '${v.name} is taken off the list.'), child: const Text('Not coming'))],
              ),
            Align(
              alignment: Alignment.centerLeft,
              child: FilledButton.tonalIcon(
                  onPressed: () => _open(GateVisitorForm(today: d.today, purposes: d.purposes, branches: d.branches, later: true)), icon: const Icon(Icons.add), label: const Text('Expected visitor')),
            ),
          ],
          if (d.before.isNotEmpty) ...[
            const Padding(padding: EdgeInsets.only(top: 12, bottom: 6), child: SectionTitle('Last 30 days')),
            for (final v in d.before) ListTile(dense: true, title: Text(v.name), subtitle: Text(_line([hwDay(v.date), v.purpose, phoneText(v.phone)]))),
          ],
        ]),
      );

  Widget _passes(GateMine d) {
    final me = ref.watch(schoolMeProvider).valueOrNull;
    final admin = me?.isAdmin ?? false;
    return RefreshIndicator(
      onRefresh: () => ref.refresh(gatePassesProvider.future),
      child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(12, 14, 12, 32), children: [
        FilledButton.icon(
            onPressed: () => _open(GatePassForm(kind: 'Child', isAdmin: admin)), icon: const Icon(Icons.backpack_outlined), label: const Padding(padding: EdgeInsets.symmetric(vertical: 8), child: Text('Child leaves early'))),
        const SizedBox(height: 8),
        ...ref.watch(gatePassesProvider).when(
              skipLoadingOnRefresh: true,
              skipLoadingOnReload: true,
              skipError: true,
              loading: () => const [Center(child: Padding(padding: EdgeInsets.all(24), child: CircularProgressIndicator()))],
              error: (e, _) => [ErrorView(error: e, onRetry: () => ref.invalidate(gatePassesProvider))],
              data: (rows) => [
                if (rows.isEmpty) const _None('No gate passes today. The gate sees a new pass at once, and the parents are told when the child leaves.'),
                for (final p in rows)
                  _Card(
                    title: p.person,
                    status: p.status,
                    words: _passWords,
                    lines: [
                      p.kind == 'Staff' ? 'Staff' : _line([p.className, 'with ${p.collector} (${p.collectorAs})']),
                      p.reason,
                      _line([if (p.outAt != null) 'Out ${p.outAt}', if (p.backAt != null) 'back ${p.backAt}']),
                    ],
                    buttons: [
                      if (p.status == 'Pending' && admin) ..._decide(context, ref, p, _busy, _run),
                      if (p.isOpen && (admin || p.byId == me?.userId))
                        TextButton(
                          onPressed: _busy
                              ? null
                              : () async {
                                  if (await _sure(context, 'Cancel the pass?', 'The gate won\'t let ${p.person} go with this pass.', 'Cancel the pass')) await _run(() => _repo.cancelPass(p.id), 'The pass is cancelled.');
                                },
                          child: const Text('Cancel the pass'),
                        ),
                    ],
                  ),
              ],
            ),
      ]),
    );
  }
}

/// For parents: the times their child left school early.
class ChildGateScreen extends ConsumerWidget {
  const ChildGateScreen({super.key, required this.childId});
  final int childId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final name = (ref.watch(schoolMeProvider).valueOrNull?.children ?? const []).where((c) => c.id == childId).map((c) => c.fullName).firstOrNull;
    return Scaffold(
      appBar: AppBar(title: Text(name == null ? 'Left early' : 'Left early · $name')),
      body: ref.watch(childGateProvider(childId)).when(
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(childGateProvider(childId))),
            data: (rows) => RefreshIndicator(
              onRefresh: () => ref.refresh(childGateProvider(childId).future),
              child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(12), children: [
                if (rows.isEmpty) const Padding(padding: EdgeInsets.symmetric(vertical: 32), child: Text('Your child hasn\'t left school early.', textAlign: TextAlign.center)),
                for (final p in rows)
                  _Card(
                    title: '${hwDay(p.date)}, ${p.outAt}',
                    lines: ['With ${p.collector} (${p.collectorAs})', _line([p.reason, if (p.allowedBy != null) 'allowed by ${p.allowedBy}', if (p.backAt != null) 'back at ${p.backAt}'])],
                  ),
              ]),
            ),
          ),
    );
  }
}
