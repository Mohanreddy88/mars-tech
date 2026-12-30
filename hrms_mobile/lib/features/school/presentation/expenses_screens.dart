import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../../core/network/api_exception.dart';
import '../../../core/widgets/error_view.dart';
import '../data/expenses.dart';
import '../data/school_admin.dart' show money;
import '../data/school_models.dart';
import '../data/school_repository.dart' show PickedFile;
import 'homework_widgets.dart' show hwDay;
import 'school_widgets.dart';
import 'setup_widgets.dart';

const _moneyIn = Color(0xFF15803D);

/// Admins: today's money and all expenses. Chosen staff: the expenses they added. Closing the day, reports and
/// corrections are on the website.
class ExpensesScreen extends ConsumerStatefulWidget {
  const ExpensesScreen({super.key, this.showList = false});

  /// From a notification about an expense: opens on the list.
  final bool showList;

  @override
  ConsumerState<ExpensesScreen> createState() => _ExpensesScreenState();
}

class _ExpensesScreenState extends ConsumerState<ExpensesScreen> {
  Future<void> _add(ExpenseOptions options) async {
    final saved = await Navigator.of(context)
        .push<bool>(MaterialPageRoute(fullscreenDialog: true, builder: (_) => ExpenseEditor(options: options)));
    if (saved != true || !mounted) return;
    ref.invalidate(expenseListProvider);
    ref.invalidate(dayMoneyProvider);
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(expenseOptionsProvider);
    final options = state.valueOrNull;
    final add = options == null
        ? null
        : FloatingActionButton.extended(onPressed: () => _add(options), icon: const Icon(Icons.add), label: const Text('Add expense'));
    if (options == null || !options.isAdmin) {
      return Scaffold(
        appBar: AppBar(title: const Text('Expenses')),
        floatingActionButton: add,
        body: state.when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(expenseOptionsProvider)),
          data: (o) => _ExpenseList(options: o),
        ),
      );
    }
    return DefaultTabController(
      length: 2,
      initialIndex: widget.showList ? 1 : 0,
      child: Scaffold(
        appBar: AppBar(title: const Text('Expenses & Day Book'), bottom: const TabBar(tabs: [Tab(text: 'Today'), Tab(text: 'Expenses')])),
        floatingActionButton: add,
        body: TabBarView(children: [const _TodayTab(), _ExpenseList(options: options)]),
      ),
    );
  }
}

/// Today's cash, money in and money out.
class _TodayTab extends ConsumerStatefulWidget {
  const _TodayTab();

  @override
  ConsumerState<_TodayTab> createState() => _TodayTabState();
}

class _TodayTabState extends ConsumerState<_TodayTab> {
  int? _branch;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);

    Widget amount(String label, double value, {Color? color}) => Expanded(
          child: Card(
            margin: EdgeInsets.zero,
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(label, style: muted),
                const SizedBox(height: 2),
                FittedBox(
                  fit: BoxFit.scaleDown,
                  child: Text(money(value), style: theme.textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w800, color: color)),
                ),
              ]),
            ),
          ),
        );

    List<Widget> lines(String title, List<MoneyLine> list) => [
          if (list.isNotEmpty) ...[
            Padding(padding: const EdgeInsets.only(bottom: 6), child: SectionTitle(title)),
            Card(
              margin: EdgeInsets.zero,
              child: Column(children: [
                for (final l in list)
                  ListTile(
                    dense: true,
                    title: Text(l.title),
                    subtitle: Text([l.method, if (l.refNo != null) l.refNo!].join(' · ')),
                    trailing: Text('${l.isIn ? '+' : '−'} ${money(l.amount)}',
                        style: TextStyle(fontWeight: FontWeight.w700, color: l.isIn ? _moneyIn : theme.colorScheme.error)),
                  ),
              ]),
            ),
          ],
        ];

    return ref.watch(dayMoneyProvider(_branch)).when(
          skipLoadingOnRefresh: true,
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(dayMoneyProvider(_branch))),
          data: (d) => RefreshIndicator(
            onRefresh: () => ref.refresh(dayMoneyProvider(_branch).future),
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(16, 12, 16, 96),
              children: [
                if (d.branches.isNotEmpty) ...[
                  DropdownButtonFormField<int>(
                    value: d.branchId,
                    isExpanded: true,
                    decoration: boxDecoration('Branch', icon: Icons.apartment),
                    items: [for (final b in d.branches) DropdownMenuItem(value: b.id, child: Text(b.name, overflow: TextOverflow.ellipsis))],
                    onChanged: (v) => setState(() => _branch = v),
                  ),
                  formGap,
                ],
                if (!d.started)
                  const Padding(
                    padding: EdgeInsets.symmetric(vertical: 48, horizontal: 16),
                    child: Text('The day book has not been started. On the website, open Expenses & Day Book and choose the first day and the cash in hand.',
                        textAlign: TextAlign.center),
                  )
                else ...[
                  Row(children: [
                    Expanded(child: Text(hwDay(d.date), style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700))),
                    if (d.closed) const Pill('Day closed', tone: PillTone.good),
                  ]),
                  const SizedBox(height: 8),
                  Card(
                    margin: EdgeInsets.zero,
                    color: theme.colorScheme.primaryContainer,
                    child: Padding(
                      padding: const EdgeInsets.all(16),
                      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                        const Text('Cash in hand now'),
                        Text(money(d.cash), style: theme.textTheme.headlineMedium?.copyWith(fontWeight: FontWeight.w800)),
                        const SizedBox(height: 4),
                        Text('Started with ${money(d.opening)} · cash in ${money(d.cashIn)} · cash out ${money(d.cashOut)}', style: theme.textTheme.bodySmall),
                      ]),
                    ),
                  ),
                  const SizedBox(height: 10),
                  Row(children: [amount('Money in', d.moneyIn, color: _moneyIn), const SizedBox(width: 10), amount('Money out', d.moneyOut, color: theme.colorScheme.error)]),
                  const SizedBox(height: 6),
                  Text('Money in and out: cash, UPI, bank, cheques and cards together.', style: muted),
                  if (d.chequeCount > 0)
                    Text('${d.chequeCount == 1 ? '1 cheque' : '${d.chequeCount} cheques'} waiting to clear, not counted: ${money(d.chequeTotal)}', style: muted),
                  if (d.linesIn.isEmpty && d.linesOut.isEmpty && d.moves.isEmpty)
                    const Padding(padding: EdgeInsets.symmetric(vertical: 32), child: Text('No money in or out yet today.', textAlign: TextAlign.center)),
                  ...lines('Money in', d.linesIn),
                  ...lines('Money out', d.linesOut),
                  ...lines('Cash and bank', d.moves),
                ],
              ],
            ),
          ),
        );
  }
}

/// The expenses of one month, newest first.
class _ExpenseList extends ConsumerStatefulWidget {
  const _ExpenseList({required this.options});
  final ExpenseOptions options;

  @override
  ConsumerState<_ExpenseList> createState() => _ExpenseListState();
}

class _ExpenseListState extends ConsumerState<_ExpenseList> {
  /// First day of the month shown.
  late DateTime _month;

  @override
  void initState() {
    super.initState();
    final t = ymdToDate(widget.options.today);
    _month = DateTime(t.year, t.month);
  }

  void _move(int by) => setState(() => _month = DateTime(_month.year, _month.month + by));

  Future<void> _open(ExpenseRec e) async {
    final changed = await showModalBottomSheet<bool>(
        context: context, showDragHandle: true, isScrollControlled: true, useSafeArea: true, builder: (_) => _ExpenseSheet(expense: e));
    if (changed == true && mounted) ref.invalidate(expenseListProvider);
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final now = ymdToDate(widget.options.today);
    final key = (from: dateToYmd(_month), to: dateToYmd(DateTime(_month.year, _month.month + 1, 0)));
    return Column(children: [
      Padding(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        child: Row(children: [
          IconButton(tooltip: 'Month before', icon: const Icon(Icons.chevron_left), onPressed: () => _move(-1)),
          Expanded(
              child: Text(DateFormat('MMMM yyyy').format(_month), textAlign: TextAlign.center, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700))),
          IconButton(
              tooltip: 'Month after', icon: const Icon(Icons.chevron_right), onPressed: _month.isBefore(DateTime(now.year, now.month)) ? () => _move(1) : null),
        ]),
      ),
      Expanded(
        child: ref.watch(expenseListProvider(key)).when(
              skipLoadingOnRefresh: true,
              loading: () => const Center(child: CircularProgressIndicator()),
              error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(expenseListProvider(key))),
              data: (d) => RefreshIndicator(
                onRefresh: () => ref.refresh(expenseListProvider(key).future),
                child: ListView(
                  physics: const AlwaysScrollableScrollPhysics(),
                  padding: const EdgeInsets.fromLTRB(12, 0, 12, 96),
                  children: [
                    if (d.rows.isEmpty)
                      Padding(
                        padding: const EdgeInsets.symmetric(vertical: 60, horizontal: 24),
                        child: Text(widget.options.isAdmin ? 'No expenses in this month.' : 'You added no expenses in this month.', textAlign: TextAlign.center),
                      )
                    else
                      Padding(
                        padding: const EdgeInsets.fromLTRB(4, 0, 4, 8),
                        child: Text('Total ${money(d.total)}', style: const TextStyle(fontWeight: FontWeight.w700)),
                      ),
                    for (final e in d.rows)
                      Card(
                        margin: const EdgeInsets.only(bottom: 8),
                        child: ListTile(
                          onTap: () => _open(e),
                          title: Text(e.type, style: const TextStyle(fontWeight: FontWeight.w700)),
                          subtitle: Text([if (e.party != null) e.party!, hwDay(e.date), e.method].join(' · ')),
                          trailing: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.end, children: [
                            Text(money(e.amount),
                                style: TextStyle(fontSize: 15, fontWeight: FontWeight.w700, decoration: e.cancelled ? TextDecoration.lineThrough : null)),
                            if (e.cancelled) const Pill('Cancelled', tone: PillTone.bad) else if (e.hasFile) const Icon(Icons.attach_file, size: 16),
                          ]),
                        ),
                      ),
                    if (d.count > d.rows.length)
                      Padding(padding: const EdgeInsets.all(12), child: Text('The newest ${d.rows.length} of ${d.count} are shown. See all on the website.', textAlign: TextAlign.center)),
                  ],
                ),
              ),
            ),
      ),
    ]);
  }
}

/// One expense: its details, the bill and the voucher.
class _ExpenseSheet extends ConsumerStatefulWidget {
  const _ExpenseSheet({required this.expense});
  final ExpenseRec expense;

  @override
  ConsumerState<_ExpenseSheet> createState() => _ExpenseSheetState();
}

class _ExpenseSheetState extends ConsumerState<_ExpenseSheet> {
  bool _busy = false;
  String? _error;

  Future<void> _run(Future<void> Function(ExpensesRepository repo) action) async {
    setState(() { _busy = true; _error = null; });
    try {
      await action(ref.read(expensesRepositoryProvider));
    } catch (e) {
      if (mounted) _error = ApiException.from(e).message;
    }
    if (mounted) setState(() => _busy = false);
  }

  Future<void> _show(String what) => _run((repo) async {
        final bytes = await repo.download(widget.expense.id, what);
        // The bill may be a photo or a PDF: its first bytes tell
        final ext = bytes.length > 3 && bytes[0] == 0x25 && bytes[1] == 0x50 ? 'pdf' : bytes.isNotEmpty && bytes[0] == 0x89 ? 'png' : 'jpg';
        if (mounted) await openBytes(context, () async => bytes, '${what == 'file' ? 'Bill' : 'Voucher'}-${widget.expense.voucherNo}.$ext');
      });

  Future<void> _attach() async {
    final photo = await pickPhoto(context);
    if (photo == null || !mounted) return;
    await _run((repo) async {
      await repo.addBill(widget.expense.id, photo);
      if (mounted) Navigator.pop(context, true);
    });
  }

  @override
  Widget build(BuildContext context) {
    final e = widget.expense;
    final theme = Theme.of(context);
    Widget row(String label, String? value) => value == null || value.isEmpty
        ? const SizedBox.shrink()
        : Padding(
            padding: const EdgeInsets.symmetric(vertical: 4),
            child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
              SizedBox(width: 110, child: Text(label, style: TextStyle(color: theme.colorScheme.onSurfaceVariant))),
              Expanded(child: Text(value)),
            ]),
          );
    return SingleChildScrollView(
      padding: const EdgeInsets.fromLTRB(20, 0, 20, 24),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisSize: MainAxisSize.min, children: [
        Text(money(e.amount), style: theme.textTheme.headlineSmall?.copyWith(fontWeight: FontWeight.w800)),
        Text(e.type, style: theme.textTheme.titleMedium),
        const SizedBox(height: 8),
        row('Paid to', e.party),
        row('Date', DateFormat('d MMM yyyy').format(ymdToDate(e.date))),
        row('Paid by', e.reference == null ? e.method : '${e.method} · ${e.reference}'),
        row('School bus', e.busName),
        row('Note', e.note),
        row('Voucher', e.voucherNo),
        row('Added by', e.byName),
        if (e.cancelled) row('Cancelled', e.cancelReason),
        if (_error != null) Padding(padding: const EdgeInsets.only(top: 8), child: Text(_error!, style: TextStyle(color: theme.colorScheme.error))),
        const SizedBox(height: 12),
        Wrap(spacing: 8, runSpacing: 8, children: [
          if (e.hasFile) FilledButton.icon(onPressed: _busy ? null : () => _show('file'), icon: const Icon(Icons.receipt_long_outlined), label: const Text('See the bill')),
          if (!e.cancelled)
            OutlinedButton.icon(onPressed: _busy ? null : _attach, icon: const Icon(Icons.photo_camera_outlined), label: Text(e.hasFile ? 'Change the bill' : 'Attach the bill')),
          OutlinedButton.icon(onPressed: _busy ? null : () => _show('voucher'), icon: const Icon(Icons.picture_as_pdf_outlined), label: const Text('Voucher')),
        ]),
        if (_busy) const Padding(padding: EdgeInsets.only(top: 12), child: LinearProgressIndicator()),
      ]),
    );
  }
}

/// Add an expense, with a photo of the bill.
class ExpenseEditor extends ConsumerStatefulWidget {
  const ExpenseEditor({super.key, required this.options});
  final ExpenseOptions options;

  @override
  ConsumerState<ExpenseEditor> createState() => _ExpenseEditorState();
}

class _ExpenseEditorState extends ConsumerState<ExpenseEditor> {
  final _amount = TextEditingController();
  final _party = TextEditingController();
  final _reference = TextEditingController();
  final _note = TextEditingController();
  int? _branch;
  int? _type;
  int? _bus;
  String _method = 'Cash';
  late String _date = widget.options.today;
  PickedFile? _bill;
  bool _saving = false;
  String? _error;

  @override
  void dispose() {
    for (final c in [_amount, _party, _reference, _note]) {
      c.dispose();
    }
    super.dispose();
  }

  bool get _cheque => _method == 'Cheque';

  /// The chosen branch's buses.
  List<({int id, String name, int? branchId})> get _buses =>
      [for (final b in widget.options.buses) if (widget.options.branches.isEmpty || b.branchId == _branch) b];

  String? _problem() {
    if (widget.options.branches.isNotEmpty && _branch == null) return 'Choose the branch.';
    if (!((double.tryParse(_amount.text) ?? 0) > 0)) return 'Enter the amount.';
    if (_type == null) return 'Choose what it was for.';
    if (_party.text.trim().isEmpty) return 'Enter who was paid.';
    if (_cheque && !RegExp(r'^\d{6}$').hasMatch(_reference.text.trim())) return 'Enter the 6-digit cheque number.';
    return null;
  }

  String? _clean(TextEditingController c) => c.text.trim().isEmpty ? null : c.text.trim();

  Future<void> _save() async {
    if (_saving) return;
    final problem = _problem();
    setState(() { _error = problem; _saving = problem == null; });
    if (problem != null) return;
    final repo = ref.read(expensesRepositoryProvider);
    final ExpenseRec saved;
    try {
      saved = await repo.add(
          branchId: _branch, date: _date, typeId: _type!, amount: double.parse(_amount.text), party: _party.text.trim(), method: _method,
          reference: _method == 'Cash' ? null : _clean(_reference), note: _clean(_note), busId: _bus);
    } catch (e) {
      if (mounted) setState(() { _error = ApiException.from(e).message; _saving = false; });
      return;
    }
    // The expense is saved: a bill that didn't upload can be attached from the list, never by saving again
    var message = 'Saved. Voucher ${saved.voucherNo}';
    var missed = false;
    if (_bill != null) {
      try {
        await repo.addBill(saved.id, _bill!);
      } catch (_) {
        missed = true;
        message = 'Voucher ${saved.voucherNo} is saved, but the bill was not sent. Open it in the list to attach the bill.';
      }
    }
    if (!mounted) return;
    toast(context, message, error: missed);
    Navigator.pop(context, true);
  }

  @override
  Widget build(BuildContext context) {
    final o = widget.options;
    final today = ymdToDate(o.today);
    final buses = _buses;
    return PopScope(
      canPop: !_saving,
      child: Scaffold(
        appBar: AppBar(title: const Text('Add expense')),
        body: ListView(
          padding: const EdgeInsets.fromLTRB(16, 12, 16, 24),
          children: spaced([
            if (o.branches.isNotEmpty)
              DropdownButtonFormField<int>(
                value: _branch,
                isExpanded: true,
                decoration: boxDecoration('Branch', icon: Icons.apartment),
                items: [for (final b in o.branches) DropdownMenuItem(value: b.id, child: Text(b.name, overflow: TextOverflow.ellipsis))],
                onChanged: (v) => setState(() { _branch = v; _bus = null; }),
              ),
            TextField(
              controller: _amount,
              keyboardType: const TextInputType.numberWithOptions(decimal: true),
              inputFormatters: [FilteringTextInputFormatter.allow(RegExp(r'^\d{0,8}\.?\d{0,2}'))],
              style: const TextStyle(fontSize: 20, fontWeight: FontWeight.w700),
              decoration: boxDecoration('Amount (₹)', icon: Icons.payments_outlined),
            ),
            DropdownButtonFormField<int>(
              value: _type,
              isExpanded: true,
              decoration: boxDecoration('What it was for', icon: Icons.category_outlined),
              items: [for (final t in o.types) DropdownMenuItem(value: t.id, child: Text(t.name, overflow: TextOverflow.ellipsis))],
              onChanged: (v) => setState(() => _type = v),
            ),
            TextField(
              controller: _party,
              maxLength: 150,
              textCapitalization: TextCapitalization.words,
              decoration: boxDecoration('Paid to', icon: Icons.storefront_outlined),
            ),
            Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              const Text('Paid by'),
              const SizedBox(height: 4),
              Wrap(spacing: 8, runSpacing: 4, children: [
                for (final m in o.methods)
                  ChoiceChip(label: Text(m), selected: _method == m, onSelected: (_) => setState(() { _method = m; _reference.clear(); })),
              ]),
            ]),
            if (_method != 'Cash')
              TextField(
                key: ValueKey(_cheque),
                controller: _reference,
                maxLength: _cheque ? 6 : 100,
                keyboardType: _cheque ? TextInputType.number : TextInputType.text,
                inputFormatters: [if (_cheque) FilteringTextInputFormatter.digitsOnly],
                decoration: boxDecoration(_cheque ? 'Cheque number' : 'Reference (optional)', icon: Icons.tag),
              ),
            DateField(
              label: 'Date',
              value: _date,
              icon: Icons.event_outlined,
              firstDate: DateTime(today.year - 2, today.month, today.day),
              lastDate: today,
              onChanged: (v) => setState(() => _date = v ?? o.today),
            ),
            if (buses.isNotEmpty)
              DropdownButtonFormField<int?>(
                key: ValueKey('bus $_branch'),
                value: _bus,
                isExpanded: true,
                decoration: boxDecoration('School bus (optional)', icon: Icons.directions_bus_outlined),
                items: [
                  const DropdownMenuItem(child: Text('Not for a bus')),
                  for (final b in buses) DropdownMenuItem(value: b.id, child: Text(b.name, overflow: TextOverflow.ellipsis)),
                ],
                onChanged: (v) => setState(() => _bus = v),
              ),
            TextField(controller: _note, maxLength: 500, decoration: boxDecoration('Note (optional)', icon: Icons.notes)),
            if (_bill == null)
              OutlinedButton.icon(
                onPressed: _saving
                    ? null
                    : () async {
                        final p = await pickPhoto(context);
                        if (p != null && mounted) setState(() => _bill = p);
                      },
                icon: const Icon(Icons.photo_camera_outlined),
                label: const Text('Photo of the bill (optional)'),
              )
            else
              Row(children: [
                ClipRRect(borderRadius: BorderRadius.circular(10), child: Image.memory(_bill!.bytes, width: 72, height: 72, fit: BoxFit.cover)),
                const SizedBox(width: 12),
                const Expanded(child: Text('Bill attached')),
                IconButton(tooltip: 'Remove the photo', icon: const Icon(Icons.close), onPressed: _saving ? null : () => setState(() => _bill = null)),
              ]),
          ]),
        ),
        // Always on screen, so a missing box is seen next to the button
        bottomNavigationBar: SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(16, 8, 16, 12 + MediaQuery.viewInsetsOf(context).bottom),
            child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              if (_error != null)
                Padding(padding: const EdgeInsets.only(bottom: 8), child: Text(_error!, style: TextStyle(color: Theme.of(context).colorScheme.error))),
              FilledButton(
                onPressed: _saving ? null : _save,
                child: _saving ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : const Text('Save'),
              ),
            ]),
          ),
        ),
      ),
    );
  }
}
