import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../../core/network/api_exception.dart';
import '../../../core/widgets/error_view.dart';
import '../data/bus.dart';
import '../data/school_repository.dart';
import 'homework_widgets.dart' show clock12;
import 'school_widgets.dart';

Future<void> _call(BuildContext context, BusContact c) async {
  final ok = await launchUrl(c.callUri, mode: LaunchMode.externalApplication);
  if (!ok && context.mounted) toast(context, 'Could not open it on this phone', error: true);
}

/// Driver / attendant: today's trips of their own routes.
class BusTripsScreen extends ConsumerWidget {
  const BusTripsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final trips = ref.watch(busTripsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('School bus')),
      body: trips.when(
        skipLoadingOnRefresh: true,
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(busTripsProvider)),
        data: (list) => RefreshIndicator(
          onRefresh: () => ref.refresh(busTripsProvider.future),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.all(12),
            children: [
              if (list.isEmpty)
                const Padding(padding: EdgeInsets.all(40), child: Text('No children are on your route yet. The school office adds them.', textAlign: TextAlign.center)),
              for (final t in list)
                Card(
                  child: ListTile(
                    contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
                    leading: Icon(t.morning ? Icons.wb_sunny_outlined : Icons.nights_stay_outlined, size: 30),
                    title: Text(t.morning ? 'Morning, to school' : 'Evening, to home', style: const TextStyle(fontWeight: FontWeight.w700)),
                    subtitle: Text([t.busName ?? t.routeName, if (t.busName != null) t.routeName, '${t.children} children'].join(' · ')),
                    trailing: t.ended
                        ? const Pill('Ended', tone: PillTone.good)
                        : t.on > 0
                            ? Pill('${t.stillOn} on the bus', tone: PillTone.info)
                            : const Icon(Icons.chevron_right),
                    onTap: () async {
                      await Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => BusTripScreen(routeId: t.routeId, direction: t.direction)));
                      ref.invalidate(busTripsProvider);
                    },
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}

/// One trip: the children stop by stop, with a button to mark each one on and off the bus.
class BusTripScreen extends ConsumerStatefulWidget {
  const BusTripScreen({super.key, required this.routeId, required this.direction});
  final int routeId;
  final String direction;

  @override
  ConsumerState<BusTripScreen> createState() => _BusTripScreenState();
}

class _BusTripScreenState extends ConsumerState<BusTripScreen> {
  BusTrip? _trip;
  Object? _error;

  /// Children whose tap is still being saved.
  final _saving = <int>{};
  bool _ending = false;

  BusRepository get _repo => ref.read(busRepositoryProvider);

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    try {
      final t = await _repo.trip(widget.routeId, widget.direction);
      if (mounted) setState(() { _trip = t; _error = null; });
    } catch (e) {
      if (!mounted) return;
      if (_trip == null) { setState(() => _error = e); } else { toast(context, ApiException.from(e).message, error: true); }
    }
  }

  Future<void> _mark(String action, List<BusRider> riders) async {
    final ids = [for (final r in riders) r.id];
    if (ids.any(_saving.contains)) return;
    setState(() => _saving.addAll(ids));
    BusTrip? next;
    final ok = await attempt(context, () async => next = await _repo.mark(widget.routeId, widget.direction, action, ids));
    if (!mounted) return;
    setState(() { _saving.removeAll(ids); if (ok) _trip = next; });
    // Answers can arrive in another order than the taps: the last one asks for the list again
    if (ok && _saving.isEmpty) await _load();
  }

  Future<bool> _ask(String title, String text, String yes) async =>
      await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: Text(title),
          content: Text(text),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
            FilledButton(onPressed: () => Navigator.pop(ctx, true), child: Text(yes)),
          ],
        ),
      ) ??
      false;

  Future<void> _undo(BusRider r) async {
    final off = r.offAt != null;
    if (await _ask('Correct ${r.fullName}?', off ? 'Marks this child as still on the bus. The parents are told.' : 'Marks this child as not on the bus. The parents are told.', 'Correct') && mounted) {
      await _mark(off ? 'NotOff' : 'NotOn', [r]);
    }
  }

  Future<void> _allOff() async {
    final on = _trip!.onBus;
    if (await _ask('Everyone off at school?', 'Marks ${on.length == 1 ? '1 child' : '${on.length} children'} as off the bus and tells the parents.', 'All off') && mounted) {
      await _mark('Off', on);
    }
  }

  Future<void> _end({bool checked = false}) async {
    setState(() => _ending = true);
    var stillOn = const <String>[];
    final ok = await attempt(context, () async => stillOn = await _repo.end(widget.routeId, widget.direction, checked: checked));
    if (!mounted) return;
    setState(() => _ending = false);
    if (!ok) return;
    if (stillOn.isEmpty) {
      toast(context, 'Trip ended');
      Navigator.of(context).pop();
      return;
    }
    final sure = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (ctx) => AlertDialog(
        icon: Icon(Icons.warning_amber_rounded, color: Theme.of(ctx).colorScheme.error, size: 40),
        title: Text(stillOn.length == 1 ? '1 child is still on the bus' : '${stillOn.length} children are still on the bus'),
        content: Text('${stillOn.join('\n')}\n\nWalk through the bus and look at every seat. If they got off, go back and mark them.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Bus is empty, end trip')),
          FilledButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Go back')),
        ],
      ),
    );
    if (sure == true && mounted) await _end(checked: true);
  }

  @override
  Widget build(BuildContext context) {
    final t = _trip;
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(
        title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(widget.direction == 'Morning' ? 'Morning, to school' : 'Evening, to home'),
          if (t != null) Text([if (t.busName != null) t.busName!, t.routeName].join(' · '), style: theme.textTheme.bodySmall),
        ]),
      ),
      body: t == null
          ? (_error == null ? const Center(child: CircularProgressIndicator()) : ErrorView(error: _error!, onRetry: () { setState(() => _error = null); _load(); }))
          : RefreshIndicator(
              onRefresh: _load,
              child: ListView(
                physics: const AlwaysScrollableScrollPhysics(),
                padding: const EdgeInsets.fromLTRB(12, 8, 12, 24),
                children: [
                  if (t.ended) Padding(padding: const EdgeInsets.all(8), child: Text('Trip ended at ${clock12(t.endedAt ?? '')}.', style: theme.textTheme.titleSmall)),
                  for (final s in t.stops) ...[
                    Padding(
                      padding: const EdgeInsets.fromLTRB(4, 14, 4, 4),
                      child: Row(children: [
                        const Icon(Icons.place_outlined, size: 20),
                        const SizedBox(width: 6),
                        Expanded(child: Text(s.name, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700))),
                        if (s.time != null) Text(clock12(s.time!), style: theme.textTheme.titleSmall),
                      ]),
                    ),
                    for (final r in s.children) _rider(context, r),
                  ],
                ],
              ),
            ),
      bottomNavigationBar: t == null
          ? null
          : SafeArea(
              child: Padding(
                padding: const EdgeInsets.fromLTRB(16, 8, 16, 12),
                child: Column(mainAxisSize: MainAxisSize.min, children: [
                  Text('${t.onBus.length} on the bus now', style: theme.textTheme.titleSmall),
                  const SizedBox(height: 8),
                  Row(children: [
                    if (t.morning && t.onBus.length > 1) ...[
                      Expanded(child: OutlinedButton(onPressed: _saving.isEmpty ? _allOff : null, child: const Text('All off at school'))),
                      const SizedBox(width: 12),
                    ],
                    Expanded(
                      child: FilledButton(
                        onPressed: t.ended || _ending || _saving.isNotEmpty || t.riders.every((r) => r.onAt == null) ? null : _end,
                        child: Text(t.ended ? 'Trip ended' : 'End trip'),
                      ),
                    ),
                  ]),
                ]),
              ),
            ),
    );
  }

  Widget _rider(BuildContext context, BusRider r) {
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    final done = r.offAt != null;
    return Card(
      key: ValueKey(r.id),
      color: r.onBus ? theme.colorScheme.primaryContainer : null,
      child: Padding(
        padding: const EdgeInsets.fromLTRB(14, 8, 8, 8),
        child: Row(children: [
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(r.fullName, style: theme.textTheme.titleSmall?.copyWith(fontWeight: FontWeight.w600)),
              Text(
                [if (r.className != null) r.className!, if (r.onAt != null) 'on ${clock12(r.onAt!)}', if (done) 'off ${clock12(r.offAt!)}'].join(' · '),
                style: muted,
              ),
              if (r.absent && r.onAt == null) const Padding(padding: EdgeInsets.only(top: 4), child: Pill('Absent today', tone: PillTone.warn)),
            ]),
          ),
          if (r.parents.isNotEmpty) IconButton(tooltip: 'Call a parent', icon: const Icon(Icons.call_outlined), onPressed: () => _callParent(r)),
          if (r.onAt != null) IconButton(tooltip: 'Correct a wrong tap', icon: const Icon(Icons.undo), onPressed: _saving.contains(r.id) ? null : () => _undo(r)),
          SizedBox(
            width: 82,
            child: _saving.contains(r.id)
                ? const Center(child: SizedBox(width: 22, height: 22, child: CircularProgressIndicator(strokeWidth: 2.5)))
                : done
                    ? const Icon(Icons.check_circle, color: Colors.green, size: 28)
                    : r.onBus
                        ? FilledButton(style: _tap, onPressed: () => _mark('Off', [r]), child: const Text('Off'))
                        : FilledButton.tonal(style: _tap, onPressed: () => _mark('On', [r]), child: const Text('On')),
          ),
        ]),
      ),
    );
  }

  static final _tap = FilledButton.styleFrom(minimumSize: const Size(82, 48), padding: EdgeInsets.zero);

  Future<void> _callParent(BusRider r) async {
    if (r.parents.length == 1) return _call(context, r.parents.single);
    final p = await showModalBottomSheet<BusContact>(
      context: context,
      showDragHandle: true,
      builder: (ctx) => SafeArea(
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          for (final p in r.parents)
            ListTile(leading: const Icon(Icons.call_outlined), title: Text('${p.name} (${p.role})'), subtitle: Text(phoneText(p.phone)), onTap: () => Navigator.pop(ctx, p)),
        ]),
      ),
    );
    if (p != null && mounted) await _call(context, p);
  }
}

/// Parents: their child's bus, stops, times and who to call.
class ChildBusScreen extends ConsumerWidget {
  const ChildBusScreen({super.key, required this.childId});
  final int childId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final bus = ref.watch(childBusProvider(childId));
    final name = ref.watch(schoolMeProvider).valueOrNull?.children.where((c) => c.id == childId).firstOrNull?.fullName;
    return Scaffold(
      appBar: AppBar(
        title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          const Text('School bus'),
          if (name != null) Text(name, style: Theme.of(context).textTheme.bodySmall),
        ]),
      ),
      body: bus.when(
        skipLoadingOnRefresh: true,
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(childBusProvider(childId))),
        data: (b) => RefreshIndicator(
          onRefresh: () => ref.refresh(childBusProvider(childId).future),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.all(12),
            children: [
              BusWays(bus: b),
              if (b.attendance && (b.morning != null || b.evening != null))
                const Padding(padding: EdgeInsets.all(8), child: Text('You get a notification each time your child gets on or off the bus.')),
            ],
          ),
        ),
      ),
    );
  }
}

/// Morning and evening bus of a child (parents' screen and the student's page).
class BusWays extends StatelessWidget {
  const BusWays({super.key, required this.bus});
  final ChildBus bus;

  @override
  Widget build(BuildContext context) {
    if (bus.morning == null && bus.evening == null) return const Padding(padding: EdgeInsets.all(8), child: Text('Not on the school bus.'));
    return Column(children: [_way(context, 'Morning, to school', bus.morning), _way(context, 'Evening, to home', bus.evening)]);
  }

  Widget _way(BuildContext context, String title, ChildBusWay? w) {
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: SizedBox(
          width: double.infinity,
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(title, style: muted),
            if (w == null)
              const Padding(padding: EdgeInsets.only(top: 6), child: Text('Not on the school bus this way.'))
            else ...[
              const SizedBox(height: 4),
              Text([w.stop, if (w.time != null) clock12(w.time!)].join(', '), style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
              Text([if (w.busName != null) '${w.busName}${w.busNumber != null ? ' (${w.busNumber})' : ''}', w.route].join(' · ')),
              if (w.onAt != null)
                Padding(
                  padding: const EdgeInsets.only(top: 10),
                  child: w.offAt != null
                      ? Pill('Got off at ${clock12(w.offAt!)}', tone: PillTone.good)
                      : Pill('On the bus since ${clock12(w.onAt!)}', tone: PillTone.info),
                ),
              for (final p in w.people)
                ListTile(
                  contentPadding: EdgeInsets.zero,
                  title: Text(p.name),
                  subtitle: Text([p.role, if (p.phone != null) phoneText(p.phone)].join(' · ')),
                  trailing: p.phone == null
                      ? null
                      : IconButton.filledTonal(tooltip: 'Call ${p.name}', icon: const Icon(Icons.call_outlined), onPressed: () => _call(context, p)),
                ),
              if (w.people.every((p) => p.phone == null) && bus.officePhone != null)
                Padding(padding: const EdgeInsets.only(top: 8), child: Text('Questions about the bus? Call the school office: ${bus.officePhone}', style: muted)),
            ],
          ]),
        ),
      ),
    );
  }
}
