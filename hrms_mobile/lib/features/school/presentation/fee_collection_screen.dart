import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../../core/network/api_exception.dart';
import '../../../core/utils/formatters.dart';
import '../../../core/widgets/error_view.dart';
import '../data/fee_collection.dart';
import '../data/school_repository.dart';
import 'fee_cheques_screen.dart';
import 'school_avatar.dart';
import 'school_widgets.dart';

String _date(String ymd) {
  final d = DateTime.tryParse(ymd);
  return d == null ? ymd : DateFormat('d MMM yyyy').format(d);
}

String _receiptFile(String no, {bool duplicate = false}) =>
    '${no.replaceAll(RegExp(r'[^A-Za-z0-9-]+'), '-')}${duplicate ? '-duplicate' : ''}.pdf';

/// Fees → Fee collection (admins): today's total, a search (name, admission no., parent, phone;
/// without a search the children with the most due), then the counter for one child.
class FeeCollectionTab extends ConsumerStatefulWidget {
  const FeeCollectionTab({super.key});

  @override
  ConsumerState<FeeCollectionTab> createState() => _FeeCollectionTabState();
}

class _FeeCollectionTabState extends ConsumerState<FeeCollectionTab> with AutomaticKeepAliveClientMixin {
  final _query = TextEditingController();
  Timer? _debounce;
  late Future<List<FeeSearchRow>> _rows = _search();

  @override
  bool get wantKeepAlive => true;

  @override
  void dispose() {
    _debounce?.cancel();
    _query.dispose();
    super.dispose();
  }

  Future<List<FeeSearchRow>> _search() => ref.read(feeCollectionRepositoryProvider).search(_query.text);

  void _reload() {
    setState(() => _rows = _search());
    ref.invalidate(feeDayProvider);
    ref.invalidate(feeChequesProvider);
  }

  Future<void> _open(FeeSearchRow r) async {
    await Navigator.of(context).push(MaterialPageRoute(builder: (_) => FeeCounterScreen(studentId: r.id, name: r.fullName)));
    if (mounted) _reload();
  }

  @override
  Widget build(BuildContext context) {
    super.build(context);
    final theme = Theme.of(context);
    final day = ref.watch(feeDayProvider).valueOrNull;
    final waiting = ref.watch(feeChequesProvider).valueOrNull;
    return RefreshIndicator(
      onRefresh: () async => _reload(),
      child: ListView(
        physics: const AlwaysScrollableScrollPhysics(),
        padding: const EdgeInsets.fromLTRB(12, 12, 12, 32),
        children: [
          Card(
            color: theme.colorScheme.primaryContainer,
            margin: EdgeInsets.zero,
            child: ListTile(
              leading: const Icon(Icons.payments_outlined),
              title: const Text("Today's collection"),
              subtitle: Text(day == null ? '…' : '${day.count} receipt${day.count == 1 ? '' : 's'}'),
              trailing: Row(mainAxisSize: MainAxisSize.min, children: [
                Text(day == null ? '' : Fmt.money(day.total), style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
                const Icon(Icons.chevron_right),
              ]),
              onTap: () async {
                await Navigator.of(context).push(MaterialPageRoute(builder: (_) => const FeeDayScreen()));
                if (mounted) _reload();
              },
            ),
          ),
          if (waiting != null && waiting.pending > 0) ...[
            const SizedBox(height: 8),
            Card(
              margin: EdgeInsets.zero,
              child: ListTile(
                leading: const Icon(Icons.account_balance_outlined),
                title: const Text('Cheques to clear'),
                subtitle: Text('${waiting.pending} waiting for the bank'),
                trailing: Row(mainAxisSize: MainAxisSize.min, children: [
                  Text(Fmt.money(waiting.pendingAmount), style: const TextStyle(fontWeight: FontWeight.w700)),
                  const Icon(Icons.chevron_right),
                ]),
                onTap: () async {
                  await Navigator.of(context).push(MaterialPageRoute(builder: (_) => const FeeChequesScreen()));
                  if (mounted) _reload();
                },
              ),
            ),
          ],
          const SizedBox(height: 12),
          TextField(
            controller: _query,
            textInputAction: TextInputAction.search,
            decoration: InputDecoration(
              prefixIcon: const Icon(Icons.search),
              hintText: 'Child, admission no., parent or phone',
              border: const OutlineInputBorder(),
              isDense: true,
              suffixIcon: _query.text.isEmpty
                  ? null
                  : IconButton(icon: const Icon(Icons.clear), onPressed: () { _query.clear(); _reload(); }),
            ),
            onChanged: (_) {
              _debounce?.cancel();
              _debounce = Timer(const Duration(milliseconds: 350), _reload);
            },
          ),
          const SizedBox(height: 8),
          FutureBuilder<List<FeeSearchRow>>(
            future: _rows,
            builder: (context, snap) {
              if (snap.hasError) return ErrorView(error: snap.error!, onRetry: _reload);
              final rows = snap.data;
              if (rows == null) return const Padding(padding: EdgeInsets.all(32), child: Center(child: CircularProgressIndicator()));
              return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(4, 4, 4, 6),
                  child: Text(_query.text.trim().isEmpty ? 'Most fees due' : '${rows.length} found',
                      style: theme.textTheme.labelLarge?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
                ),
                if (rows.isEmpty)
                  Padding(
                    padding: const EdgeInsets.all(24),
                    child: Text(_query.text.trim().isEmpty ? 'Nothing is due. 🎉' : 'No child matches.', textAlign: TextAlign.center),
                  ),
                for (final r in rows)
                  Card(
                    margin: const EdgeInsets.only(bottom: 6),
                    child: ListTile(
                      onTap: () => _open(r),
                      leading: SchoolAvatar(kind: 'students', id: r.id, version: r.photoUpdatedAt, name: r.fullName, gender: r.gender),
                      title: Text(r.fullName, style: const TextStyle(fontWeight: FontWeight.w600)),
                      subtitle: Text([
                        r.className ?? 'No class',
                        if (r.admissionNo != null) '#${r.admissionNo}',
                        if (r.parent != null) r.parent!,
                      ].join(' · ')),
                      trailing: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.end, children: [
                        Text(r.due > 0 ? Fmt.money(r.due) : 'Nothing due',
                            style: TextStyle(fontWeight: FontWeight.w700, color: r.due > 0 ? theme.colorScheme.error : null)),
                        if (r.advance > 0) Text('advance ${Fmt.money(r.advance)}', style: theme.textTheme.labelSmall),
                      ]),
                    ),
                  ),
              ]);
            },
          ),
        ],
      ),
    );
  }
}

/// The counter for one child: what is due (grouped by fee for term-wise fees), the payment, the
/// receipt; and the child's recent receipts (reprint as DUPLICATE, cancel one made by mistake).
class FeeCounterScreen extends ConsumerStatefulWidget {
  const FeeCounterScreen({super.key, required this.studentId, required this.name});
  final int studentId;
  final String name;

  @override
  ConsumerState<FeeCounterScreen> createState() => _FeeCounterScreenState();
}

class _FeeCounterScreenState extends ConsumerState<FeeCounterScreen> {
  FeeStudent? _s;
  Object? _error;
  /// Term-wise: the fee being paid ("Tuition fee"); null = everything.
  String? _kind;
  final Set<int> _ticked = {};
  bool _useAdvance = true;
  String _method = 'Cash';
  final _amount = TextEditingController();
  final _reference = TextEditingController();
  final _bank = TextEditingController();
  /// The date written on the cheque.
  String _chequeDate = '';
  final _note = TextEditingController();
  late String _paidOn;
  bool _amountEdited = false;
  bool _saving = false;
  /// The office chose to take money although nothing has to be collected now.
  bool _payOpen = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _amount.dispose();
    _reference.dispose();
    _bank.dispose();
    _note.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    setState(() { _error = null; });
    try {
      final s = await ref.read(feeCollectionRepositoryProvider).student(widget.studentId);
      if (!mounted) return;
      setState(() {
        _s = s;
        _payOpen = false;
        _paidOn = s.today;
        _amountEdited = false;
        _useAdvance = true;
        _method = s.methods.contains('Cash') ? 'Cash' : (s.methods.firstOrNull ?? 'Cash');
        _reference.clear();
        _bank.clear();
        _chequeDate = s.today;
        _note.clear();
        if (s.termWise) {
          final kinds = _kinds(s);
          _kind = kinds.contains('Tuition fee') ? 'Tuition fee' : kinds.firstOrNull;
          _tickKind();
        } else {
          _kind = null;
          _ticked
            ..clear()
            ..addAll(s.due.where((d) => !d.isFuture).map((d) => d.id));
        }
        _refreshAmount();
      });
    } catch (e) {
      if (mounted) setState(() => _error = e);
    }
  }

  /// Tuition and transport first (the termed fees), then admission fees as they come.
  List<String> _kinds(FeeStudent s) {
    int order(String k) => k == 'Tuition fee' ? 0 : k == 'Transport fee' ? 1 : 2;
    final kinds = s.due.map((d) => d.kind).toSet().toList();
    return kinds..sort((a, b) => order(a).compareTo(order(b)));
  }

  List<DueItem> get _shown => _s == null ? const [] : _s!.due.where((d) => _kind == null || d.kind == _kind).toList();

  void _tickKind() {
    _ticked
      ..clear()
      ..addAll(_shown.map((d) => d.id));
  }

  double get _tickedDue => _s == null ? 0 : _s!.due.where((d) => _ticked.contains(d.id)).fold(0.0, (t, d) => t + d.balance);
  double get _advanceUsed => !_useAdvance || _s == null ? 0 : (_s!.advance < _tickedDue ? _s!.advance : _tickedDue);

  void _refreshAmount() {
    if (_amountEdited) return;
    final v = _tickedDue - _advanceUsed;
    _amount.text = v <= 0 ? '' : (v == v.roundToDouble() ? v.toStringAsFixed(0) : v.toStringAsFixed(2));
  }

  /// Take money although nothing is due now: an advance, a later term early, or besides a waiting cheque.
  Future<void> _openPay(CounterStatus st) async {
    if (st.state == 'ChequeWaiting') {
      final ok = await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: const Text('A cheque is already waiting'),
          content: const Text('A cheque for these fees is with the bank. If you collect now and the cheque clears too, the extra is kept as advance.'),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Go back')),
            FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Take another payment')),
          ],
        ),
      );
      if (ok != true || !mounted) return;
    }
    setState(() {
      _payOpen = true;
      // Monthly fees paid early: start with the next month
      if (_ticked.isEmpty && _s!.due.isNotEmpty) _ticked.add(_s!.due.first.id);
      _refreshAmount();
    });
  }

  /// Nothing to collect now: say so, so the same fees aren't taken twice.
  Widget _statusCard(CounterStatus st) {
    final (icon, color, title, text) = switch (st.state) {
      'Paid' => (Icons.check_circle, const Color(0xFF16A34A), 'All fees collected${st.year != null ? ' for ${st.year}' : ''}',
          ['Total paid ${Fmt.money(st.paid)}', if (st.lastReceipt != null) 'last receipt ${st.lastReceipt!.no} on ${_date(st.lastReceipt!.paidOn)}'].join(' · ')),
      'NotDueYet' => (Icons.event_available, const Color(0xFF475569), 'Nothing due now',
          'Next: ${st.nextLabel ?? ''}, ${Fmt.money(st.nextBalance)}, due ${_date(st.nextDue)}'),
      'ChequeWaiting' => (Icons.hourglass_bottom, const Color(0xFFB45309), 'Cheque waiting for the bank',
          'It covers everything due now, so there is nothing to collect. The receipt is made when you mark it cleared.'),
      _ => (Icons.sell_outlined, const Color(0xFF475569), 'No fees set yet', 'This student has no fees. Set them on the website, then collect.'),
    };
    final receipt = st.lastReceipt;
    return Card(
      margin: EdgeInsets.zero,
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Icon(icon, color: color),
            const SizedBox(width: 8),
            Expanded(child: Text(title, style: TextStyle(fontSize: 16, fontWeight: FontWeight.w700, color: color))),
          ]),
          const SizedBox(height: 6),
          Text(text),
          const SizedBox(height: 8),
          Wrap(spacing: 8, children: [
            if (receipt != null && st.state != 'NoFees')
              OutlinedButton.icon(
                onPressed: () => openBytes(context, () => ref.read(feeCollectionRepositoryProvider).receiptPdf(receipt.id, duplicate: true),
                    _receiptFile(receipt.no, duplicate: true)),
                icon: const Icon(Icons.print_outlined),
                label: const Text('Print receipt'),
              ),
            TextButton(
              onPressed: () => _openPay(st),
              child: Text(switch (st.state) {
                'NotDueYet' => 'Collect early',
                'ChequeWaiting' => 'Take another payment',
                _ => 'Take advance payment',
              }),
            ),
          ]),
          if (st.invoices.isNotEmpty)
            ExpansionTile(
              tilePadding: EdgeInsets.zero,
              shape: const Border(),
              title: const Text('View invoices'),
              children: [
                for (final i in st.invoices)
                  ListTile(
                    dense: true,
                    contentPadding: EdgeInsets.zero,
                    title: Text(i.label),
                    subtitle: Text(i.no),
                    trailing: Text(Fmt.money(i.total), style: const TextStyle(fontWeight: FontWeight.w700)),
                    onTap: () => openBytes(context, () => ref.read(schoolRepositoryProvider).invoicePdf(i.id), '${i.no}.pdf'),
                  ),
              ],
            ),
        ]),
      ),
    );
  }

  Future<void> _pickDate() async {
    final today = DateTime.parse(_s!.today);
    final d = await showDatePicker(
      context: context,
      initialDate: DateTime.tryParse(_paidOn) ?? today,
      firstDate: DateTime(today.year - 1, today.month, today.day),
      lastDate: today,
    );
    if (d != null) setState(() => _paidOn = DateFormat('yyyy-MM-dd').format(d));
  }

  Future<void> _pickChequeDate() async {
    final today = DateTime.parse(_s!.today);
    final d = await showDatePicker(
      context: context,
      helpText: 'Date written on the cheque',
      initialDate: DateTime.tryParse(_chequeDate) ?? today,
      firstDate: DateTime(today.year, today.month - 3, today.day),
      lastDate: DateTime(today.year + 1, today.month, today.day),
    );
    if (d != null) setState(() => _chequeDate = DateFormat('yyyy-MM-dd').format(d));
  }

  Future<void> _collect() async {
    final s = _s!;
    final amount = double.tryParse(_amount.text.trim()) ?? 0;
    if (amount < 0) return toast(context, "Amounts can't be negative.", error: true);
    if (amount <= 0 && _advanceUsed <= 0) return toast(context, 'Enter the amount received.', error: true);
    if (_method == 'Cheque' && amount > 0 && !RegExp(r'^\d{6}$').hasMatch(_reference.text.trim())) {
      return toast(context, 'Enter the cheque number: the 6 digits printed at the bottom left of the cheque.', error: true);
    }
    if (_method == 'Cheque' && amount > 0 && _bank.text.trim().isEmpty) {
      return toast(context, "Enter the bank's name from the cheque.", error: true);
    }
    if (_ticked.isEmpty && amount > 0) {
      final ok = await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: const Text('Keep it as advance?'),
          content: Text('Nothing is ticked, so ${Fmt.money(amount)} will be kept as advance for ${s.fullName}.'),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
            FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Keep as advance')),
          ],
        ),
      );
      if (ok != true) return;
    }
    if (!mounted) return;
    setState(() => _saving = true);
    try {
      final repo = ref.read(feeCollectionRepositoryProvider);
      final r = await repo.collect(
        studentId: s.id,
        invoiceIds: _ticked.toList(),
        method: _method,
        amount: amount,
        reference: _reference.text.trim().isEmpty ? null : _reference.text.trim(),
        bankName: _bank.text.trim(),
        chequeDate: _chequeDate,
        useAdvance: _useAdvance,
        paidOn: _paidOn,
        note: _note.text.trim().isEmpty ? null : _note.text.trim(),
      );
      if (!mounted) return;
      setState(() => _saving = false);
      await _receiptDone(r);
      await _load();
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      toast(context, ApiException.from(e).message, error: true);
    }
  }

  Future<void> _receiptDone(CollectedReceipt r) => showDialog<void>(
        context: context,
        builder: (ctx) => AlertDialog(
          icon: const Icon(Icons.check_circle, color: Color(0xFF16A34A), size: 40),
          title: Text(r.id == 0 ? 'Cheque received' : 'Receipt ${r.receiptNo}'),
          content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
            for (final c in r.cheques) ...[
              Text('Cheque ${c.chequeNo} · ${Fmt.money(c.amount)}', style: const TextStyle(fontWeight: FontWeight.w700)),
              const Text('It waits for the bank. The fees stay due; the receipt is made when you mark it cleared under Cheques to clear.'),
            ],
            if (r.id != 0) Text('Received ${Fmt.money(r.amount)}', style: const TextStyle(fontWeight: FontWeight.w700)),
            if (r.advanceUsed > 0) Text('Advance used: ${Fmt.money(r.advanceUsed)}'),
            if (r.advanceAdded > 0) Text('Kept as advance: ${Fmt.money(r.advanceAdded)}'),
            if (r.paidFor != null) ...[const SizedBox(height: 6), Text('Paid for: ${r.paidFor}')],
          ]),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('Done')),
            for (final c in r.cheques)
              FilledButton(
                onPressed: () => openBytes(ctx, () => ref.read(feeCollectionRepositoryProvider).chequeSlip(c.id), '${c.slipNo}.pdf'),
                child: const Text('Slip PDF'),
              ),
            if (r.id != 0) FilledButton.icon(
              onPressed: () => openBytes(ctx, () => ref.read(feeCollectionRepositoryProvider).receiptPdf(r.id), _receiptFile(r.receiptNo)),
              icon: const Icon(Icons.picture_as_pdf_outlined),
              label: const Text('Receipt PDF'),
            ),
          ],
        ),
      );

  @override
  Widget build(BuildContext context) {
    final s = _s;
    return Scaffold(
      appBar: AppBar(title: Text(s?.fullName ?? widget.name)),
      body: _error != null
          ? ErrorView(error: _error!, onRetry: _load)
          : s == null
              ? const Center(child: CircularProgressIndicator())
              : RefreshIndicator(onRefresh: _load, child: _body(s)),
    );
  }

  Widget _body(FeeStudent s) {
    final theme = Theme.of(context);
    final muted = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    final kinds = _kinds(s);
    final st = s.status;
    final showPay = _payOpen || st == null || st.state == 'Due';
    return ListView(
      padding: const EdgeInsets.fromLTRB(12, 8, 12, 32),
      children: [
        Card(
          margin: EdgeInsets.zero,
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Padding(
                padding: const EdgeInsets.only(bottom: 8),
                child: SchoolAvatar(kind: 'students', id: s.id, version: s.photoUpdatedAt, name: s.fullName, gender: s.gender, radius: 26),
              ),
              Text([s.className ?? 'No class', if (s.admissionNo != null) 'Adm. no. ${s.admissionNo}'].join(' · '),
                  style: const TextStyle(fontWeight: FontWeight.w600)),
              for (final p in s.parents)
                Text('${p.relationship ?? 'Parent'}: ${p.name}${p.phone != null ? ' · ${phoneText(p.phone)}' : ''}', style: muted),
              if (s.advance > 0) ...[
                const SizedBox(height: 6),
                Pill('Advance ${Fmt.money(s.advance)}', tone: PillTone.info),
              ],
            ]),
          ),
        ),
        if (s.totals.isNotEmpty) ...[
          const SizedBox(height: 12),
          Text('Fees this child has', style: theme.textTheme.titleSmall),
          const SizedBox(height: 4),
          Card(
            margin: EdgeInsets.zero,
            child: Column(children: [
              for (final t in s.totals)
                ListTile(
                  dense: true,
                  title: Text(t.kind),
                  subtitle: Text('Billed ${Fmt.money(t.total)} · paid ${Fmt.money(t.paid)}'),
                  trailing: t.balance > 0
                      ? Text(Fmt.money(t.balance), style: TextStyle(fontWeight: FontWeight.w700, color: theme.colorScheme.error))
                      : const Pill('Paid', tone: PillTone.good),
                ),
            ]),
          ),
        ],
        for (final c in s.cheques) ...[
          const SizedBox(height: 8),
          Card(
            margin: EdgeInsets.zero,
            child: ListTile(
              dense: true,
              leading: const Icon(Icons.hourglass_bottom),
              title: Text('Cheque ${c.chequeNo} · ${Fmt.money(c.amount)}'),
              subtitle: Text('Received ${_date(c.receivedOn)}, waiting for the bank. The fees stay due until then.'),
            ),
          ),
        ],
        const SizedBox(height: 16),
        if (!showPay) _statusCard(st),
        if (showPay) ...[
        Text('Due', style: theme.textTheme.titleSmall),
        if (s.due.isEmpty)
          const Padding(padding: EdgeInsets.all(16), child: Text('Nothing is due. Money taken now is kept as advance.'))
        else ...[
          if (s.termWise && kinds.length > 1)
            SizedBox(
              height: 48,
              child: ListView(scrollDirection: Axis.horizontal, children: [
                for (final k in [...kinds, null])
                  Padding(
                    padding: const EdgeInsets.only(right: 6, top: 6),
                    child: ChoiceChip(
                      label: Text(k ?? 'Everything'),
                      selected: _kind == k,
                      onSelected: (_) => setState(() { _kind = k; _tickKind(); _refreshAmount(); }),
                    ),
                  ),
              ]),
            ),
          const SizedBox(height: 4),
          Card(
            margin: EdgeInsets.zero,
            child: Column(children: [
              for (final d in _shown)
                CheckboxListTile(
                  value: _ticked.contains(d.id),
                  onChanged: (v) => setState(() {
                    v == true ? _ticked.add(d.id) : _ticked.remove(d.id);
                    _refreshAmount();
                  }),
                  controlAffinity: ListTileControlAffinity.leading,
                  title: Text(d.label, style: const TextStyle(fontWeight: FontWeight.w600)),
                  subtitle: Text('Due ${_date(d.dueDate)}${d.paid > 0 ? ' · paid ${Fmt.money(d.paid)} of ${Fmt.money(d.total)}' : ''}'),
                  secondary: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.end, children: [
                    Text(Fmt.money(d.balance), style: const TextStyle(fontWeight: FontWeight.w700)),
                    if (d.isOverdue) const Pill('Overdue', tone: PillTone.bad) else if (d.isFuture) const Pill('Ahead'),
                  ]),
                ),
            ]),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(4, 6, 4, 0),
            child: Text('Ticked: ${Fmt.money(_tickedDue)}. Money clears the earliest first; a smaller amount is a part payment.',
                style: muted),
          ),
        ],
        const SizedBox(height: 16),
        Text('Payment', style: theme.textTheme.titleSmall),
        const SizedBox(height: 8),
        if (s.advance > 0)
          SwitchListTile(
            contentPadding: EdgeInsets.zero,
            title: Text('Use the advance first (${Fmt.money(s.advance)})'),
            subtitle: _advanceUsed > 0 ? Text('${Fmt.money(_advanceUsed)} of it goes to the ticked fees') : null,
            value: _useAdvance,
            onChanged: (v) => setState(() { _useAdvance = v; _refreshAmount(); }),
          ),
        Row(children: [
          Expanded(
            child: DropdownButtonFormField<String>(
              value: _method,
              decoration: const InputDecoration(labelText: 'Paid by', border: OutlineInputBorder(), isDense: true),
              items: [for (final m in s.methods) DropdownMenuItem(value: m, child: Text(m))],
              onChanged: (v) => setState(() {
                // A cheque number is not a transaction id: start the box again
                if (v != _method && (v == 'Cheque' || _method == 'Cheque')) _reference.clear();
                _method = v ?? _method;
              }),
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: TextField(
              controller: _amount,
              keyboardType: const TextInputType.numberWithOptions(decimal: true),
              inputFormatters: [FilteringTextInputFormatter.allow(RegExp(r'[0-9.]'))],
              decoration: const InputDecoration(labelText: 'Amount received', border: OutlineInputBorder(), isDense: true),
              onChanged: (_) => _amountEdited = true,
            ),
          ),
        ]),
        if (_method != 'Cash') ...[
          const SizedBox(height: 10),
          TextField(
            controller: _reference,
            key: ValueKey(_method == 'Cheque'),
            maxLength: _method == 'Cheque' ? 6 : 100,
            keyboardType: _method == 'Cheque' ? TextInputType.number : TextInputType.text,
            inputFormatters: [if (_method == 'Cheque') FilteringTextInputFormatter.digitsOnly],
            decoration: InputDecoration(
                labelText: _method == 'Cheque' ? 'Cheque no. (6 digits)' : 'Reference / transaction id (optional)',
                border: const OutlineInputBorder(),
                isDense: true),
          ),
        ],
        if (_method == 'Cheque') ...[
          const SizedBox(height: 10),
          TextField(
            controller: _bank,
            maxLength: 100,
            decoration: const InputDecoration(
                labelText: 'Bank', hintText: 'e.g. State Bank of India', border: OutlineInputBorder(), isDense: true, counterText: ''),
          ),
          const SizedBox(height: 10),
          OutlinedButton.icon(
            onPressed: _pickChequeDate,
            icon: const Icon(Icons.edit_calendar_outlined),
            label: Text('Date on the cheque: ${_date(_chequeDate)}'),
          ),
        ],
        const SizedBox(height: 10),
        Row(children: [
          Expanded(
            child: OutlinedButton.icon(
              onPressed: _pickDate,
              icon: const Icon(Icons.event),
              label: Text(_paidOn == s.today ? 'Today' : _date(_paidOn)),
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: TextField(
              controller: _note,
              maxLength: 200,
              decoration: const InputDecoration(labelText: 'Note (optional)', border: OutlineInputBorder(), isDense: true, counterText: ''),
            ),
          ),
        ]),
        const SizedBox(height: 14),
        FilledButton.icon(
          onPressed: _saving ? null : _collect,
          style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(48)),
          icon: _saving
              ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
              : const Icon(Icons.receipt_long_outlined),
          label: Text(_method == 'Cheque' ? 'Save the cheque' : 'Collect and make receipt'),
        ),
        ],
        if (s.receipts.isNotEmpty) ...[
          const SizedBox(height: 20),
          Text('Recent receipts', style: theme.textTheme.titleSmall),
          const SizedBox(height: 4),
          Card(
            margin: EdgeInsets.zero,
            child: Column(children: [
              for (final r in s.receipts) ReceiptTile(receipt: r, onChanged: _load),
            ]),
          ),
        ],
      ],
    );
  }
}

/// A receipt row: tap for the PDF (a reprint is marked DUPLICATE) or to cancel it.
class ReceiptTile extends ConsumerWidget {
  const ReceiptTile({super.key, required this.receipt, required this.onChanged, this.showChild = false});
  final ReceiptRow receipt;
  final Future<void> Function() onChanged;
  final bool showChild;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final r = receipt;
    final repo = ref.read(feeCollectionRepositoryProvider);
    return ListTile(
      dense: true,
      title: Text(showChild ? '${r.studentName ?? ''}${r.className != null ? ' · ${r.className}' : ''}' : r.receiptNo,
          style: TextStyle(fontWeight: FontWeight.w600, decoration: r.cancelled ? TextDecoration.lineThrough : null)),
      subtitle: Text([if (showChild) r.receiptNo else _date(r.paidOn), r.methods].join(' · '),
          maxLines: 2, overflow: TextOverflow.ellipsis),
      trailing: r.cancelled
          ? const Pill('Cancelled', tone: PillTone.bad)
          : Text(Fmt.money(r.amount), style: const TextStyle(fontWeight: FontWeight.w700)),
      onTap: () async {
        final pick = await showModalBottomSheet<String>(
          context: context,
          showDragHandle: true,
          builder: (ctx) => SafeArea(
            child: Column(mainAxisSize: MainAxisSize.min, children: [
              ListTile(title: Text('Receipt ${r.familyReceiptNo ?? r.receiptNo}', style: const TextStyle(fontWeight: FontWeight.w700))),
              ListTile(leading: const Icon(Icons.picture_as_pdf_outlined), title: const Text('Reprint (marked DUPLICATE)'),
                  onTap: () => Navigator.pop(ctx, 'pdf')),
              if (!r.cancelled)
                ListTile(
                  leading: Icon(Icons.cancel_outlined, color: Theme.of(ctx).colorScheme.error),
                  title: Text(r.familyReceiptNo != null ? 'Cancel the whole family payment' : 'Cancel this receipt'),
                  onTap: () => Navigator.pop(ctx, 'cancel'),
                ),
            ]),
          ),
        );
        if (!context.mounted) return;
        if (pick == 'pdf') {
          await openBytes(context, () => repo.receiptPdf(r.id, duplicate: true), _receiptFile(r.receiptNo, duplicate: true));
        } else if (pick == 'cancel') {
          final reason = await _askReason(context);
          if (reason == null || !context.mounted) return;
          if (await attempt(context, () => repo.cancel(r.id, reason), done: 'Receipt cancelled')) await onChanged();
        }
      },
    );
  }

  Future<String?> _askReason(BuildContext context) {
    final c = TextEditingController();
    return showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Cancel the receipt?'),
        content: Column(mainAxisSize: MainAxisSize.min, children: [
          const Text('The money comes off the fees it paid. Say why (kept in the audit log).'),
          const SizedBox(height: 10),
          TextField(controller: c, maxLength: 300, autofocus: true,
              decoration: const InputDecoration(labelText: 'Reason', border: OutlineInputBorder())),
        ]),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('Keep it')),
          FilledButton(
            onPressed: () {
              if (c.text.trim().isNotEmpty) Navigator.pop(ctx, c.text.trim());
            },
            child: const Text('Cancel receipt'),
          ),
        ],
      ),
    ).whenComplete(c.dispose);
  }
}

/// The receipts of a day (default today) and their total.
class FeeDayScreen extends ConsumerStatefulWidget {
  const FeeDayScreen({super.key});

  @override
  ConsumerState<FeeDayScreen> createState() => _FeeDayScreenState();
}

class _FeeDayScreenState extends ConsumerState<FeeDayScreen> {
  String? _date;
  late Future<FeeDay> _load = _fetch();

  Future<FeeDay> _fetch() => ref.read(feeCollectionRepositoryProvider).day(_date);

  Future<void> _reload() async {
    setState(() => _load = _fetch());
    await _load;
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Collections'), actions: [
        IconButton(
          tooltip: 'Pick a day',
          icon: const Icon(Icons.calendar_month_outlined),
          onPressed: () async {
            final now = DateTime.now();
            final d = await showDatePicker(
                context: context,
                initialDate: DateTime.tryParse(_date ?? '') ?? now,
                firstDate: DateTime(now.year - 2),
                lastDate: now);
            if (d != null) {
              _date = DateFormat('yyyy-MM-dd').format(d);
              _reload();
            }
          },
        ),
      ]),
      body: FutureBuilder<FeeDay>(
        future: _load,
        builder: (context, snap) {
          if (snap.hasError) return ErrorView(error: snap.error!, onRetry: _reload);
          final d = snap.data;
          if (d == null) return const Center(child: CircularProgressIndicator());
          final theme = Theme.of(context);
          return RefreshIndicator(
            onRefresh: _reload,
            child: ListView(padding: const EdgeInsets.fromLTRB(12, 12, 12, 32), children: [
              Text(DateFormat('EEEE, d MMMM yyyy').format(DateTime.parse(d.date)), style: theme.textTheme.titleMedium),
              Text('${d.count} receipt${d.count == 1 ? '' : 's'} · ${Fmt.money(d.total)}',
                  style: theme.textTheme.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
              const SizedBox(height: 10),
              if (d.receipts.isEmpty) const Padding(padding: EdgeInsets.all(24), child: Center(child: Text('No receipts on this day.'))),
              if (d.receipts.isNotEmpty)
                Card(
                  margin: EdgeInsets.zero,
                  child: Column(children: [
                    for (final r in d.receipts) ReceiptTile(receipt: r, onChanged: _reload, showChild: true),
                  ]),
                ),
            ]),
          );
        },
      ),
    );
  }
}
