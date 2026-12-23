import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../../core/utils/formatters.dart';
import '../../../core/widgets/error_view.dart';
import '../data/fee_collection.dart';
import 'school_widgets.dart';

String _day(String ymd) {
  final d = DateTime.tryParse(ymd);
  return d == null ? ymd : DateFormat('d MMM yyyy').format(d);
}

/// Cheques waiting for the bank (India): "Cleared" makes the receipt and tells the parents; "Bounced"
/// keeps the reason. Cleared, bounced and removed ones are listed on the website.
class FeeChequesScreen extends ConsumerStatefulWidget {
  const FeeChequesScreen({super.key});

  @override
  ConsumerState<FeeChequesScreen> createState() => _FeeChequesScreenState();
}

class _FeeChequesScreenState extends ConsumerState<FeeChequesScreen> {
  late Future<ChequeList> _load = _fetch();
  int? _busy;

  FeeCollectionRepository get _repo => ref.read(feeCollectionRepositoryProvider);
  Future<ChequeList> _fetch() => _repo.cheques();

  Future<void> _reload() async {
    setState(() => _load = _fetch());
    await _load;
  }

  Future<void> _run(FeeCheque c, Future<void> Function() action, String done) async {
    setState(() => _busy = c.id);
    final ok = await attempt(context, action, done: done);
    if (!mounted) return;
    setState(() => _busy = null);
    if (ok) await _reload();
  }

  Future<void> _clear(FeeCheque c, String today) async {
    final last = DateTime.parse(today);
    // Not before it was received, nor before the date written on it
    final first = DateTime.parse(c.chequeDate.compareTo(c.receivedOn) > 0 ? c.chequeDate : c.receivedOn);
    final d = await showDatePicker(
      context: context,
      helpText: 'Date the bank cleared cheque ${c.chequeNo}',
      confirmText: 'Make the receipt',
      initialDate: last,
      firstDate: first,
      lastDate: last,
    );
    if (d == null || !mounted) return;
    await _run(c, () => _repo.clearCheque(c.id, DateFormat('yyyy-MM-dd').format(d)), 'Cheque cleared. The receipt was made.');
  }

  Future<void> _bounce(FeeCheque c) async {
    final reason = TextEditingController();
    var tell = true;
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, set) => AlertDialog(
          title: const Text('Cheque bounced?'),
          content: Column(mainAxisSize: MainAxisSize.min, children: [
            Text('${c.chequeNo} · ${Fmt.money(c.amount)} from ${c.studentName}. No receipt was made, so the fees stay due.'),
            const SizedBox(height: 10),
            TextField(controller: reason, maxLength: 300, autofocus: true, onChanged: (_) => set(() {}),
                decoration: const InputDecoration(labelText: 'Why the bank returned it', hintText: 'e.g. Insufficient funds', border: OutlineInputBorder())),
            CheckboxListTile(
              contentPadding: EdgeInsets.zero,
              controlAffinity: ListTileControlAffinity.leading,
              value: tell,
              onChanged: (v) => set(() => tell = v ?? true),
              title: const Text('Tell the parents in the app'),
            ),
          ]),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
            FilledButton(onPressed: reason.text.trim().isEmpty ? null : () => Navigator.pop(ctx, true), child: const Text('Mark bounced')),
          ],
        ),
      ),
    );
    final text = reason.text.trim();
    if (ok != true || !mounted) return;
    await _run(c, () => _repo.bounceCheque(c.id, text, tellParents: tell), 'Marked bounced. The fees are still due.');
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(title: const Text('Cheques')),
      body: FutureBuilder<ChequeList>(
        future: _load,
        builder: (context, snap) {
          if (snap.hasError) return ErrorView(error: snap.error!, onRetry: _reload);
          final d = snap.data;
          if (d == null) return const Center(child: CircularProgressIndicator());
          return RefreshIndicator(
            onRefresh: _reload,
            child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(12, 12, 12, 32), children: [
              Text('${Fmt.money(d.pendingAmount)} waiting for the bank', style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
              const SizedBox(height: 10),
              if (d.cheques.isEmpty) const Padding(padding: EdgeInsets.all(24), child: Center(child: Text('No cheques waiting.'))),
              for (final c in d.cheques)
                Card(
                  margin: const EdgeInsets.only(bottom: 8),
                  child: Padding(
                    padding: const EdgeInsets.all(12),
                    child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      Row(children: [
                        Expanded(child: Text(c.studentName, style: const TextStyle(fontWeight: FontWeight.w600))),
                        Text(Fmt.money(c.amount), style: const TextStyle(fontWeight: FontWeight.w700)),
                      ]),
                      Text('Cheque ${c.chequeNo}${c.bankName == null ? '' : ' · ${c.bankName}'} · dated ${_day(c.chequeDate)}'),
                      Text('Received ${_day(c.receivedOn)} · ${c.paidFor}', style: theme.textTheme.bodySmall),
                      const SizedBox(height: 6),
                      if (_busy == c.id)
                        const LinearProgressIndicator()
                      else
                        Wrap(spacing: 8, children: [
                          FilledButton(
                              onPressed: _busy != null || c.chequeDate.compareTo(d.today) > 0 ? null : () => _clear(c, d.today),
                              child: const Text('Cleared')),
                          OutlinedButton(onPressed: _busy != null ? null : () => _bounce(c), child: const Text('Bounced')),
                          TextButton(
                              onPressed: () => openBytes(context, () => _repo.chequeSlip(c.id), '${c.slipNo}.pdf'), child: const Text('Slip')),
                        ]),
                      if (c.chequeDate.compareTo(d.today) > 0)
                        Text('Can be deposited from ${_day(c.chequeDate)}', style: theme.textTheme.bodySmall),
                    ]),
                  ),
                ),
            ]),
          );
        },
      ),
    );
  }
}
