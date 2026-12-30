import 'dart:async';
import 'dart:math';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_exception.dart';
import '../../../core/widgets/error_view.dart';
import '../data/school_admin.dart' show money;
import '../data/school_repository.dart';
import '../data/store.dart';
import 'code_scanner.dart';
import 'homework_widgets.dart' show hwDay;
import 'school_widgets.dart';
import 'setup_widgets.dart';

/// Store staff: sell, hand over what is still to be given, and see the stock. Everything else is on the website.
class StoreScreen extends ConsumerWidget {
  const StoreScreen({super.key, this.tab = 0, this.low = false});

  /// 0 sell, 1 to be given, 2 stock.
  final int tab;

  /// From a low-stock notice: the stock list starts with what is low.
  final bool low;

  @override
  Widget build(BuildContext context, WidgetRef ref) => DefaultTabController(
        length: 3,
        initialIndex: tab,
        child: Scaffold(
          appBar: AppBar(title: const Text('School store'), bottom: const TabBar(tabs: [Tab(text: 'Sell'), Tab(text: 'To be given'), Tab(text: 'Stock')])),
          body: TabBarView(children: [const _Sell(), const _Waiting(), _Stock(low: low)]),
        ),
      );
}

void _refresh(WidgetRef ref) {
  ref.invalidate(storeCounterProvider);
  ref.invalidate(storeWaitingProvider);
}

String _times(String name, int qty) => qty == 1 ? name : '$name × $qty';

class _Sell extends ConsumerStatefulWidget {
  const _Sell();

  @override
  ConsumerState<_Sell> createState() => _SellState();
}

class _SellState extends ConsumerState<_Sell> with AutomaticKeepAliveClientMixin {
  final _who = TextEditingController();
  final _reference = TextEditingController();
  Timer? _typing;
  List<StoreBuyer> _hits = const [];
  StoreBuyer? _buyer;
  List<CartLine> _cart = [];
  bool _toFees = false;
  String _method = 'Cash';
  StoreSale? _done;
  bool _busy = false;

  /// The same for one list until it is saved, so pressing twice sells once.
  String _key = _newKey();
  static String _newKey() => '${DateTime.now().millisecondsSinceEpoch.toRadixString(36)}-${Random().nextInt(1 << 31).toRadixString(36)}';

  StoreRepository get _repo => ref.read(storeRepositoryProvider);

  @override
  bool get wantKeepAlive => true;

  @override
  void dispose() {
    _typing?.cancel();
    _who.dispose();
    _reference.dispose();
    super.dispose();
  }

  Future<bool> _run(Future<void> Function() action) async {
    if (_busy) return false;
    setState(() => _busy = true);
    final ok = await attempt(context, action);
    if (mounted) setState(() => _busy = false);
    return ok;
  }

  void _search(String text) {
    _typing?.cancel();
    final q = text.trim();
    if (q.length < 2) {
      setState(() => _hits = const []);
      return;
    }
    _typing = Timer(const Duration(milliseconds: 300), () async {
      try {
        final hits = await _repo.people(q);
        if (mounted && q == _who.text.trim()) setState(() => _hits = hits);
      } catch (e) {
        if (mounted) toast(context, ApiException.from(e).message, error: true);
      }
    });
  }

  Future<void> _scan() async {
    final code = await ref.read(codeScannerProvider)(context, 'Scan the ID card');
    if (code != null && mounted) await _open(() => _repo.scanned(code.trim()));
  }

  Future<void> _open(Future<StoreBuyer> Function() load) => _run(() async {
        final b = await load();
        if (!mounted) return;
        setState(() {
          _buyer = b;
          _hits = const [];
          _who.clear();
          if (!b.isChild) _toFees = false;
          // A child buys in the store of their own branch
          if (b.isChild) _cart.removeWhere((l) => l.item.branchId != b.branchId);
        });
      });

  void _next() => setState(() {
        _buyer = null;
        _cart = [];
        _done = null;
        _toFees = false;
        _method = 'Cash';
        _reference.clear();
        _key = _newKey();
      });

  /// One sale is always from one branch.
  bool _own(int? branchId) => _buyer?.isChild == true ? branchId == _buyer!.branchId : _cart.isEmpty || branchId == _cart.first.item.branchId;

  void _addSet(StoreSet s, List<StoreItem> items) {
    final lines = setLines(s, items);
    setState(() { for (final l in lines) { cartAdd(_cart, l.item, l.size, l.qty); } });
    if (lines.length < s.lines.length) toast(context, 'Something in ${s.name} isn\'t sold any more and was left out.');
  }

  Future<void> _add(List<StoreItem> items) async {
    final picked = await showModalBottomSheet<(StoreItem, StoreSize)>(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => _PickSheet(items: [for (final i in items) if (i.isActive && i.forSale && _own(i.branchId)) i]),
    );
    if (picked != null && mounted) setState(() => cartAdd(_cart, picked.$1, picked.$2));
  }

  void _setSize(CartLine l, int id) => setState(() {
        final size = l.item.sizes.firstWhere((s) => s.id == id);
        final same = _cart.where((x) => x != l && x.size?.id == id).firstOrNull;
        if (same != null) {
          same.qty += l.qty;
          _cart.remove(l);
        } else {
          l.size = size;
        }
      });

  Future<void> _save() async {
    final noSize = _cart.where((l) => l.size == null).firstOrNull;
    if (noSize != null) {
      toast(context, 'Choose the size of ${noSize.item.name}.', error: true);
      return;
    }
    final p = _buyer!, total = cartTotal(_cart), fees = _toFees && total > 0;
    if (!fees && total > 0) {
      // Money can't be undone here: say the amount once more
      final yes = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: Text('${money(total)} received?'),
          content: Text('From ${p.name}, by $_method.'),
          actions: [TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Not yet')), FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Received'))],
        ),
      );
      if (yes != true || !mounted) return;
    }
    await _run(() async {
      try {
        final ref0 = _reference.text.trim();
        final sale = await _repo.sell(p, _cart, method: fees ? null : _method, reference: _method == 'Cash' || ref0.isEmpty ? null : ref0, key: _key);
        if (mounted) setState(() => _done = sale);
      } finally {
        // Also when it was refused: the stock or a price may have changed
        if (mounted) _refresh(ref);
      }
    });
  }

  Future<void> _give(StoreSaleLine l, int qty) => _run(() async {
        await _repo.give(l.id, qty);
        final b = await _repo.buyer(_buyer!.kind, _buyer!.id);
        if (!mounted) return;
        setState(() => _buyer = b);
        _refresh(ref);
        toast(context, '${_times(l.name, qty)} is given to ${b.name}.');
      });

  @override
  Widget build(BuildContext context) {
    super.build(context);
    // New stock and prices for what is on the list already
    ref.listen(storeCounterProvider, (_, next) {
      final items = next.valueOrNull?.items;
      if (items == null || next.isLoading || _done != null) return;
      setState(() => _cart = [
            for (final l in _cart)
              if (items.where((i) => i.id == l.item.id).firstOrNull case final i?) CartLine(i, i.sizes.where((s) => s.id == l.size?.id).firstOrNull, l.qty),
          ]);
    });
    return ref.watch(storeCounterProvider).when(
          skipLoadingOnRefresh: true,
          skipLoadingOnReload: true,
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(storeCounterProvider)),
          data: (d) => _done != null ? _doneView(_done!) : _form(d.items, d.sets, d.methods),
        );
  }

  Widget _doneView(StoreSale s) => ListView(padding: const EdgeInsets.all(16), children: [
        Card(
          color: const Color(0xFFDCFCE7),
          child: Padding(
            padding: const EdgeInsets.all(18),
            child: DefaultTextStyle.merge(
              style: const TextStyle(color: Color(0xFF14532D)),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text('${money(s.total)} · ${s.person}', style: const TextStyle(fontSize: 19, fontWeight: FontWeight.w800)),
                const SizedBox(height: 4),
                Text(s.invoiceNo != null ? 'Added to the fees: invoice ${s.invoiceNo}. The parents are told.' : 'Paid. Sale ${s.saleNo}.'),
                if (s.waiting > 0) Text('${s.waiting} still to be given.', style: const TextStyle(fontWeight: FontWeight.w700)),
              ]),
            ),
          ),
        ),
        formGap,
        FilledButton(onPressed: _next, child: const Padding(padding: EdgeInsets.symmetric(vertical: 8), child: Text('Next person'))),
        const SizedBox(height: 8),
        OutlinedButton.icon(onPressed: () => openBytes(context, () => _repo.receipt(s.id), 'Store-${s.saleNo}.pdf'), icon: const Icon(Icons.receipt_long_outlined), label: const Text('Receipt')),
      ]);

  Widget _form(List<StoreItem> items, List<StoreSet> sets, List<String> methods) {
    final theme = Theme.of(context);
    final b = _buyer, total = cartTotal(_cart);
    final waiting = [for (final s in b?.sales ?? const <StoreSale>[]) for (final l in s.lines) if (l.waiting > 0) l];
    final stock = {for (final i in items) for (final s in i.sizes) s.id: s.stock};
    final own = [for (final s in sets) if (_own(s.branchId)) s];
    // The sets of the child's class first
    own.sort((x, y) => (b?.setIds.contains(x.id) == true ? 0 : 1) - (b?.setIds.contains(y.id) == true ? 0 : 1));
    return ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 32), children: [
      if (_busy) const LinearProgressIndicator() else const SizedBox(height: 4),
      const Padding(padding: EdgeInsets.only(bottom: 8), child: SectionTitle('1. Child or staff')),
      if (b == null) ...[
        TextField(
          controller: _who,
          onChanged: _search,
          textInputAction: TextInputAction.search,
          decoration: boxDecoration('Name or number', icon: Icons.person_search_outlined)
              .copyWith(suffixIcon: IconButton(tooltip: 'Scan the ID card', icon: const Icon(Icons.qr_code_scanner), onPressed: _busy ? null : _scan)),
        ),
        for (final h in _hits) ListTile(dense: true, title: Text(h.name), subtitle: Text(h.detail), trailing: const Icon(Icons.chevron_right), onTap: () => _open(() => _repo.buyer(h.kind, h.id))),
      ] else
        Card(
          margin: EdgeInsets.zero,
          child: Column(children: [
            ListTile(
              title: Text(b.name, style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text(b.detail),
              trailing: IconButton(tooltip: 'Next person', icon: const Icon(Icons.close), onPressed: _busy ? null : _next),
            ),
            for (final l in waiting)
              ListTile(
                dense: true,
                title: Text(_times(l.name, l.waiting)),
                subtitle: const Text('Bought before, still to be given'),
                trailing: (stock[l.sizeId] ?? 0) > 0
                    ? FilledButton.tonal(onPressed: _busy ? null : () => _give(l, min(l.waiting, stock[l.sizeId]!)), child: Text(stock[l.sizeId]! < l.waiting ? 'Give ${stock[l.sizeId]}' : 'Give'))
                    : const Pill('Out of stock', tone: PillTone.warn),
              ),
          ]),
        ),
      const Padding(padding: EdgeInsets.only(top: 10, bottom: 8), child: SectionTitle('2. What')),
      if (own.isNotEmpty)
        Wrap(spacing: 8, children: [
          for (final s in own.take(8)) ActionChip(avatar: const Icon(Icons.library_add_outlined, size: 18), label: Text(s.name), onPressed: () => _addSet(s, items)),
        ]),
      for (final l in _cart) _line(l),
      OutlinedButton.icon(onPressed: () => _add(items), icon: const Icon(Icons.add), label: const Text('Add something')),
      if (_cart.isNotEmpty) ...[
        const Padding(padding: EdgeInsets.only(top: 10, bottom: 4), child: SectionTitle('3. Payment')),
        Padding(
          padding: const EdgeInsets.symmetric(vertical: 6),
          child: Row(mainAxisAlignment: MainAxisAlignment.spaceBetween, children: [
            const Text('Total', style: TextStyle(fontWeight: FontWeight.w600)),
            Text(money(total), style: theme.textTheme.headlineSmall?.copyWith(fontWeight: FontWeight.w800)),
          ]),
        ),
        if (total > 0) ...[
          if (b == null || b.isChild)
            SegmentedButton<bool>(
              segments: const [ButtonSegment(value: false, label: Text('Pay now')), ButtonSegment(value: true, label: Text('Add to fees'))],
              selected: {_toFees},
              onSelectionChanged: (v) => setState(() => _toFees = v.first),
            ),
          if (_toFees)
            Padding(padding: const EdgeInsets.only(top: 10), child: Text('An invoice is made and the parents are told. They pay it with the fees.', style: theme.textTheme.bodySmall))
          else ...[
            formGap,
            DropdownButtonFormField<String>(
              initialValue: _method,
              decoration: boxDecoration('Paid by'),
              items: [for (final m in methods) DropdownMenuItem(value: m, child: Text(m))],
              onChanged: (v) => setState(() => _method = v ?? 'Cash'),
            ),
            if (_method != 'Cash') ...[formGap, TextField(controller: _reference, maxLength: 100, decoration: boxDecoration('Reference (optional)'))],
          ],
        ],
        formGap,
        FilledButton(
          onPressed: _busy || b == null ? null : _save,
          child: Padding(
            padding: const EdgeInsets.symmetric(vertical: 8),
            child: Text(b == null ? 'Choose who it is for' : _toFees && total > 0 ? 'Add ${money(total)} to the fees' : 'Paid ${money(total)}'),
          ),
        ),
      ],
    ]);
  }

  Widget _line(CartLine l) {
    final theme = Theme.of(context);
    final sizes = l.item.inUse;
    return Card(
      child: Padding(
        padding: const EdgeInsets.fromLTRB(14, 8, 4, 8),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Expanded(child: Text(l.item.name, style: const TextStyle(fontWeight: FontWeight.w600))),
            Text(money(l.qty * l.price), style: const TextStyle(fontWeight: FontWeight.w700)),
            IconButton(tooltip: 'Take off ${l.item.name}', icon: const Icon(Icons.close, size: 20), onPressed: () => setState(() => _cart.remove(l))),
          ]),
          Row(children: [
            Expanded(child: Align(alignment: Alignment.centerLeft, child: sizes.length < 2 ? null : ActionChip(
                label: Text(l.size == null ? 'Choose size' : 'Size ${l.size!.size}'),
                side: l.size == null ? BorderSide(color: theme.colorScheme.error) : null,
                onPressed: () async {
                  final id = await showDialog<int>(
                    context: context,
                    builder: (context) => SimpleDialog(title: Text(l.item.name), children: [
                      for (final s in sizes)
                        SimpleDialogOption(
                          onPressed: () => Navigator.pop(context, s.id),
                          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                            Text(s.size, style: const TextStyle(fontWeight: FontWeight.w700)),
                            Text('${s.stock == 0 ? 'none left' : '${s.stock} left'} · ${money(s.price)}', style: theme.textTheme.bodySmall),
                          ]),
                        ),
                    ]),
                  );
                  if (id != null && mounted) _setSize(l, id);
                },
            ))),
            IconButton(tooltip: 'One less', icon: const Icon(Icons.remove_circle_outline), onPressed: l.qty > 1 ? () => setState(() => l.qty--) : null),
            Text('${l.qty}', style: theme.textTheme.titleMedium),
            IconButton(tooltip: 'One more', icon: const Icon(Icons.add_circle_outline), onPressed: () => setState(() => l.qty++)),
          ]),
          if (l.waiting > 0) Pill(l.waiting == l.qty ? 'Out of stock: to be given later' : '${l.waiting} to be given later', tone: PillTone.warn),
        ]),
      ),
    );
  }
}

/// The things for sale; a tap on a size adds it.
class _PickSheet extends StatefulWidget {
  const _PickSheet({required this.items});
  final List<StoreItem> items;

  @override
  State<_PickSheet> createState() => _PickSheetState();
}

class _PickSheetState extends State<_PickSheet> {
  String _q = '';

  @override
  Widget build(BuildContext context) {
    final found = [for (final i in widget.items) if ('${i.name} ${i.category}'.toLowerCase().contains(_q)) i];
    return SizedBox(
      height: MediaQuery.sizeOf(context).height * .8,
      child: Column(children: [
        Padding(padding: const EdgeInsets.fromLTRB(16, 0, 16, 8), child: TextField(onChanged: (v) => setState(() => _q = v.trim().toLowerCase()), decoration: boxDecoration('Search the store', icon: Icons.search))),
        Expanded(
          child: found.isEmpty
              ? Center(child: Text(widget.items.isEmpty ? 'No items yet. Add them on the website.' : 'Nothing found'))
              : ListView(padding: EdgeInsets.fromLTRB(16, 0, 16, 24 + MediaQuery.viewInsetsOf(context).bottom), children: [
                  for (final i in found)
                    Padding(
                      padding: const EdgeInsets.symmetric(vertical: 6),
                      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                        Text(i.name, style: const TextStyle(fontWeight: FontWeight.w600)),
                        Wrap(spacing: 8, children: [
                          for (final s in i.inUse)
                            ActionChip(
                              label: Text([if (s.size.isNotEmpty) s.size, s.stock == 0 ? 'none left' : '${s.stock} left', money(s.price)].join(' · ')),
                              onPressed: () => Navigator.pop(context, (i, s)),
                            ),
                        ]),
                      ]),
                    ),
                ]),
        ),
      ]),
    );
  }
}

class _Waiting extends ConsumerStatefulWidget {
  const _Waiting();

  @override
  ConsumerState<_Waiting> createState() => _WaitingState();
}

class _WaitingState extends ConsumerState<_Waiting> {
  String _q = '';
  bool _busy = false;

  Future<void> _give(StoreWaiting w) async {
    final qty = min(w.qty, w.stock);
    setState(() => _busy = true);
    await attempt(context, () => ref.read(storeRepositoryProvider).give(w.id, qty), done: '${_times(w.item, qty)} is given to ${w.person}.');
    if (!mounted) return;
    setState(() => _busy = false);
    _refresh(ref);
  }

  @override
  Widget build(BuildContext context) => Column(children: [
        Padding(padding: const EdgeInsets.fromLTRB(16, 14, 16, 6), child: TextField(onChanged: (v) => setState(() => _q = v.trim().toLowerCase()), decoration: boxDecoration('Name, class or item', icon: Icons.search))),
        Expanded(
          child: ref.watch(storeWaitingProvider).when(
                skipLoadingOnRefresh: true,
                loading: () => const Center(child: CircularProgressIndicator()),
                error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(storeWaitingProvider)),
                data: (all) {
                  final rows = [for (final w in all) if ('${w.item} ${w.person} ${w.className ?? 'staff'}'.toLowerCase().contains(_q)) w];
                  if (rows.isEmpty) return Center(child: Text(all.isEmpty ? 'Everything is given.' : 'Nothing found'));
                  return RefreshIndicator(
                    onRefresh: () => ref.refresh(storeWaitingProvider.future),
                    child: ListView(padding: const EdgeInsets.fromLTRB(12, 4, 12, 24), physics: const AlwaysScrollableScrollPhysics(), children: [
                      for (final w in rows)
                        Card(
                          child: ListTile(
                            title: Text(_times(w.item, w.qty), style: const TextStyle(fontWeight: FontWeight.w600)),
                            subtitle: Text('${w.person} · ${w.className ?? 'Staff'}\nBought on ${hwDay(w.date)}'),
                            isThreeLine: true,
                            trailing: w.stock > 0
                                ? FilledButton(onPressed: _busy ? null : () => _give(w), child: Text(w.stock < w.qty ? 'Give ${w.stock}' : 'Give'))
                                : const Pill('Out of stock', tone: PillTone.warn),
                          ),
                        ),
                    ]),
                  );
                },
              ),
        ),
      ]);
}

class _Stock extends ConsumerStatefulWidget {
  const _Stock({required this.low});
  final bool low;

  @override
  ConsumerState<_Stock> createState() => _StockState();
}

class _StockState extends ConsumerState<_Stock> {
  String _q = '';
  late bool _low = widget.low;

  @override
  Widget build(BuildContext context) => Column(children: [
        Padding(padding: const EdgeInsets.fromLTRB(16, 14, 16, 0), child: TextField(onChanged: (v) => setState(() => _q = v.trim().toLowerCase()), decoration: boxDecoration('Search items', icon: Icons.search))),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 16),
          child: Align(alignment: Alignment.centerLeft, child: FilterChip(label: const Text('Low stock only'), selected: _low, onSelected: (v) => setState(() => _low = v))),
        ),
        Expanded(
          child: ref.watch(storeCounterProvider).when(
                skipLoadingOnRefresh: true,
                loading: () => const Center(child: CircularProgressIndicator()),
                error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(storeCounterProvider)),
                data: (d) {
                  final rows = [for (final i in d.items) if (i.isActive && (!_low || i.inUse.any((s) => s.low)) && '${i.name} ${i.category}'.toLowerCase().contains(_q)) i];
                  if (rows.isEmpty) return Center(child: Text(_low ? 'Nothing is low.' : d.items.isEmpty ? 'No items yet. Add them on the website.' : 'Nothing found'));
                  return RefreshIndicator(
                    onRefresh: () => ref.refresh(storeCounterProvider.future),
                    child: ListView(padding: const EdgeInsets.fromLTRB(12, 4, 12, 24), physics: const AlwaysScrollableScrollPhysics(), children: [
                      for (final i in rows)
                        Card(
                          child: Padding(
                            padding: const EdgeInsets.all(14),
                            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                              Text(i.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                              Text([i.category, i.forSale ? money(i.price) : 'own use'].join(' · '), style: Theme.of(context).textTheme.bodySmall),
                              const SizedBox(height: 8),
                              Wrap(spacing: 6, runSpacing: 6, children: [
                                for (final s in i.inUse)
                                  Pill('${s.size.isEmpty ? '' : '${s.size}: '}${s.stock}${s.waiting > 0 ? ', ${s.waiting} to give' : ''}', tone: s.low || s.stock == 0 ? PillTone.warn : PillTone.good),
                              ]),
                            ]),
                          ),
                        ),
                    ]),
                  );
                },
              ),
        ),
      ]);
}

/// A parent's child: what was bought, what is still to be given, and the receipts.
class ChildStoreScreen extends ConsumerWidget {
  const ChildStoreScreen({super.key, required this.childId});
  final int childId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final children = ref.watch(schoolMeProvider).valueOrNull?.children ?? const [];
    final name = children.where((c) => c.id == childId).map((c) => c.fullName).firstOrNull;
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(title: Text(name == null ? 'School store' : 'School store · $name')),
      body: ref.watch(childStoreProvider(childId)).when(
            loading: () => const Center(child: CircularProgressIndicator()),
            error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(childStoreProvider(childId))),
            data: (sales) => RefreshIndicator(
              onRefresh: () => ref.refresh(childStoreProvider(childId).future),
              child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(12), children: [
                if (sales.isEmpty) const Padding(padding: EdgeInsets.symmetric(vertical: 32), child: Text('Nothing was bought from the school store yet.', textAlign: TextAlign.center)),
                for (final s in sales)
                  Card(
                    child: Padding(
                      padding: const EdgeInsets.fromLTRB(16, 14, 16, 8),
                      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                        Row(children: [
                          Expanded(child: Text(hwDay(s.date), style: const TextStyle(fontWeight: FontWeight.w700))),
                          Text(money(s.total), style: const TextStyle(fontWeight: FontWeight.w800)),
                        ]),
                        Text(s.saleNo, style: theme.textTheme.bodySmall),
                        const Divider(),
                        for (final l in s.lines)
                          Padding(
                            padding: const EdgeInsets.symmetric(vertical: 4),
                            child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                              Expanded(
                                child: Wrap(spacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
                                  Text(_times(l.name, l.qty)),
                                  if (l.waiting > 0) Pill(l.qty > 1 ? '${l.waiting} to be given' : 'To be given', tone: PillTone.warn),
                                  if (l.returned > 0) Pill(l.qty > 1 ? '${l.returned} returned' : 'Returned', tone: PillTone.neutral),
                                ]),
                              ),
                              Text(money(l.qty * l.price)),
                            ]),
                          ),
                        Row(children: [
                          if (s.balance > 0) Flexible(child: Pill('${money(s.balance)} to pay with the fees', tone: PillTone.warn)) else const Pill('Paid', tone: PillTone.good),
                          const Spacer(),
                          TextButton(onPressed: () => openBytes(context, () => ref.read(storeRepositoryProvider).receipt(s.id), 'Store-${s.saleNo}.pdf'), child: Text(s.invoiceNo != null ? 'List' : 'Receipt')),
                        ]),
                      ]),
                    ),
                  ),
              ]),
            ),
          ),
    );
  }
}
