import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

// Fee Collection counter (HrmsApi FeeCollectionController, /api/school/fee-collection, admins):
// find a child, see every fee still due (India: terms of tuition / transport, admission fees,
// the caution deposit), take the money and share the receipt. Family payments, the one-time
// concession and the call list stay on the website.

double _d(Object? v) => (v as num?)?.toDouble() ?? 0;
int _i(Object? v) => (v as num?)?.toInt() ?? 0;
String? _s(Object? v) => v is String && v.isNotEmpty ? v : null;
List<T> _list<T>(Object? v, T Function(Map<String, dynamic>) f) =>
    v is List ? v.whereType<Map<String, dynamic>>().map(f).toList() : <T>[];

class FeeSearchRow {
  const FeeSearchRow({required this.id, required this.fullName, this.admissionNo, this.className, this.parent,
      this.phone, required this.due, required this.advance, this.gender, this.photoUpdatedAt});
  final int id;
  final String fullName;
  /// "Boy" / "Girl" and the photo's version (null = no photo): the picture beside the name.
  final String? gender;
  final String? photoUpdatedAt;
  final String? admissionNo;
  final String? className;
  final String? parent;
  final String? phone;
  final double due;
  final double advance;

  factory FeeSearchRow.fromJson(Map<String, dynamic> j) => FeeSearchRow(
        id: _i(j['id']),
        fullName: j['fullName'] as String? ?? '',
        admissionNo: _s(j['admissionNo']),
        className: _s(j['className']),
        parent: _s(j['parent']),
        phone: _s(j['phone']),
        due: _d(j['due']),
        advance: _d(j['advance']),
        gender: _s(j['gender']),
        photoUpdatedAt: _s(j['photoUpdatedAt']),
      );
}

/// One invoice still due: a month, or (India) a term of a fee / an admission fee.
class DueItem {
  const DueItem({required this.id, required this.invoiceNo, required this.label, required this.kind, this.category,
      required this.dueDate, required this.total, required this.paid, required this.balance,
      required this.isFuture, required this.isOverdue});
  final int id;
  final String invoiceNo;
  /// "Term 1 – Tuition fee", "Registration fee", "Mar 2026"
  final String label;
  /// "Tuition fee", "Transport fee", "Registration fee", "Monthly fees"
  final String kind;
  final String? category;
  final String dueDate; // yyyy-MM-dd
  final double total;
  final double paid;
  final double balance;
  final bool isFuture;
  final bool isOverdue;

  factory DueItem.fromJson(Map<String, dynamic> j) => DueItem(
        id: _i(j['id']),
        invoiceNo: j['invoiceNo'] as String? ?? '',
        label: j['label'] as String? ?? '',
        kind: j['kind'] as String? ?? '',
        category: _s(j['category']),
        dueDate: j['dueDate'] as String? ?? '',
        total: _d(j['total']),
        paid: _d(j['amountPaid']),
        balance: _d(j['balance']),
        isFuture: j['isFuture'] == true,
        isOverdue: j['isOverdue'] == true,
      );
}

class FeeKindTotal {
  const FeeKindTotal({required this.kind, required this.total, required this.paid, required this.balance});
  final String kind;
  final double total;
  final double paid;
  final double balance;
  factory FeeKindTotal.fromJson(Map<String, dynamic> j) =>
      FeeKindTotal(kind: j['kind'] as String? ?? '', total: _d(j['total']), paid: _d(j['paid']), balance: _d(j['balance']));
}

class ReceiptRow {
  const ReceiptRow({required this.id, required this.receiptNo, this.familyReceiptNo, required this.paidOn,
      required this.amount, required this.methods, required this.cancelled, this.studentName, this.className});
  final int id;
  final String receiptNo;
  final String? familyReceiptNo;
  final String paidOn;
  final double amount;
  final String methods;
  final bool cancelled;
  final String? studentName;
  final String? className;

  factory ReceiptRow.fromJson(Map<String, dynamic> j) => ReceiptRow(
        id: _i(j['id']),
        receiptNo: j['receiptNo'] as String? ?? '',
        familyReceiptNo: _s(j['familyReceiptNo']),
        paidOn: (j['paidOn'] as String? ?? '').split('T').first,
        amount: _d(j['amountReceived']),
        methods: j['methods'] as String? ?? '',
        cancelled: j['status'] == 'Cancelled',
        studentName: _s(j['studentName']),
        className: _s(j['className']),
      );
}

/// A cheque waiting for the bank (India): the fees stay due and the receipt is made when it clears.
class FeeCheque {
  const FeeCheque({required this.id, required this.slipNo, required this.studentName, required this.paidFor, required this.amount,
      required this.chequeNo, this.bankName, required this.chequeDate, required this.receivedOn});
  final int id;
  final String slipNo;
  final String studentName;
  final String paidFor;
  final double amount;
  final String chequeNo;
  final String? bankName;
  final String chequeDate; // yyyy-MM-dd
  final String receivedOn;

  factory FeeCheque.fromJson(Map<String, dynamic> j) => FeeCheque(
        id: _i(j['id']),
        slipNo: j['slipNo'] as String? ?? '',
        studentName: j['studentName'] as String? ?? '',
        paidFor: j['paidFor'] as String? ?? '',
        amount: _d(j['amount']),
        chequeNo: j['chequeNo'] as String? ?? '',
        bankName: _s(j['bankName']),
        chequeDate: j['chequeDate'] as String? ?? '',
        receivedOn: j['receivedOn'] as String? ?? '',
      );
}

class ChequeList {
  const ChequeList({required this.today, required this.pending, required this.pendingAmount, required this.cheques});
  final String today;
  final int pending;
  final double pendingAmount;
  final List<FeeCheque> cheques;
  factory ChequeList.fromJson(Map<String, dynamic> j) => ChequeList(
        today: j['today'] as String? ?? '',
        pending: _i(j['pending']),
        pendingAmount: _d(j['pendingAmount']),
        cheques: _list(j['cheques'], FeeCheque.fromJson),
      );
}

/// What the counter shows before money is taken; the payment boxes open by themselves only for 'Due'.
class CounterStatus {
  const CounterStatus({required this.state, this.year, required this.paid, this.lastReceipt, this.nextLabel,
      required this.nextBalance, required this.nextDue, required this.invoices});
  /// Due, Paid, NotDueYet, ChequeWaiting, NoFees
  final String state;
  final String? year;
  final double paid;
  final ({int id, String no, String paidOn})? lastReceipt;
  final String? nextLabel;
  final double nextBalance;
  final String nextDue;
  /// All paid: the year's invoices (fees paid together are one).
  final List<({int id, String no, String label, double total})> invoices;

  factory CounterStatus.fromJson(Map<String, dynamic> j) {
    final r = (j['lastReceipt'] as Map?)?.cast<String, dynamic>();
    final n = (j['next'] as Map?)?.cast<String, dynamic>();
    return CounterStatus(
      state: j['state'] as String? ?? 'Due',
      year: _s(j['year']),
      paid: _d(j['paid']),
      lastReceipt: r == null ? null : (id: _i(r['id']), no: r['receiptNo'] as String? ?? '', paidOn: r['paidOn'] as String? ?? ''),
      nextLabel: _s(n?['label']),
      nextBalance: _d(n?['balance']),
      nextDue: n?['dueDate'] as String? ?? '',
      invoices: _list(j['invoices'],
          (i) => (id: _i(i['id']), no: i['invoiceNo'] as String? ?? '', label: i['label'] as String? ?? '', total: _d(i['total']))),
    );
  }
}

class FeeStudent {
  const FeeStudent({required this.id, required this.fullName, this.admissionNo, this.className, required this.parents,
      required this.totals, required this.due, required this.advance, required this.receipts, required this.today,
      required this.methods, this.gender, this.photoUpdatedAt, this.cheques = const [], this.status});
  final int id;
  final String fullName;
  final String? admissionNo;
  final String? className;
  final String? gender;
  final String? photoUpdatedAt;
  /// Waiting for the bank; their fees are still in [due].
  final List<FeeCheque> cheques;
  /// Null from an older server: the payment boxes always show.
  final CounterStatus? status;
  final List<({String name, String? relationship, String? phone})> parents;
  final List<FeeKindTotal> totals;
  final List<DueItem> due;
  final double advance;
  final List<ReceiptRow> receipts;
  final String today;
  final List<String> methods;

  /// Term-wise fees (India): items have a category.
  bool get termWise => due.any((d) => d.category != null);

  factory FeeStudent.fromJson(Map<String, dynamic> j) {
    final s = (j['student'] as Map?)?.cast<String, dynamic>() ?? const {};
    return FeeStudent(
      id: _i(s['id']),
      fullName: s['fullName'] as String? ?? '',
      admissionNo: _s(s['admissionNo']),
      className: _s(s['className']),
      gender: _s(s['gender']),
      photoUpdatedAt: _s(s['photoUpdatedAt']),
      parents: [
        for (final p in (s['parents'] as List? ?? const []).whereType<Map<String, dynamic>>())
          (name: p['fullName'] as String? ?? '', relationship: _s(p['relationship']), phone: _s(p['phone'])),
      ],
      totals: _list(j['totals'], FeeKindTotal.fromJson),
      due: _list(j['months'], DueItem.fromJson),
      advance: _d(j['advance']),
      receipts: _list(j['receipts'], ReceiptRow.fromJson),
      cheques: _list(j['cheques'], FeeCheque.fromJson),
      status: j['status'] is Map ? CounterStatus.fromJson((j['status'] as Map).cast<String, dynamic>()) : null,
      today: j['today'] as String? ?? '',
      methods: (j['methods'] as List? ?? const []).whereType<String>().toList(),
    );
  }
}

class CollectedReceipt {
  const CollectedReceipt({required this.id, required this.receiptNo, required this.amount, required this.advanceUsed,
      required this.advanceAdded, required this.paidFor, this.cheques = const []});
  /// 0 = no receipt yet, only cheques.
  final int id;
  final String receiptNo;
  final double amount;
  final double advanceUsed;
  final double advanceAdded;
  final String? paidFor;
  final List<FeeCheque> cheques;
  factory CollectedReceipt.fromJson(Map<String, dynamic> j) => CollectedReceipt(
        id: _i(j['id']),
        receiptNo: j['receiptNo'] as String? ?? '',
        amount: _d(j['amountReceived']),
        advanceUsed: _d(j['advanceUsed']),
        advanceAdded: _d(j['advanceAdded']),
        paidFor: _s(j['paidFor']),
        cheques: _list(j['cheques'], FeeCheque.fromJson),
      );
}

class FeeDay {
  const FeeDay({required this.date, required this.count, required this.total, required this.receipts});
  final String date;
  final int count;
  final double total;
  final List<ReceiptRow> receipts;
  factory FeeDay.fromJson(Map<String, dynamic> j) => FeeDay(
        date: j['date'] as String? ?? '',
        count: _i(j['count']),
        total: _d(j['total']),
        receipts: _list(j['receipts'], ReceiptRow.fromJson),
      );
}

class FeeCollectionRepository {
  FeeCollectionRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/fee-collection';

  Future<List<FeeSearchRow>> search(String q) async {
    final r = await _dio.get<List<dynamic>>('$_base/search', queryParameters: {if (q.trim().isNotEmpty) 'q': q.trim()});
    return _list(r.data, FeeSearchRow.fromJson);
  }

  Future<FeeStudent> student(int id) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/students/$id');
    return FeeStudent.fromJson(r.data ?? const {});
  }

  Future<CollectedReceipt> collect({
    required int studentId,
    required List<int> invoiceIds,
    required String method,
    required double amount,
    String? reference,
    String? bankName,
    String? chequeDate,
    required bool useAdvance,
    required String paidOn,
    String? note,
  }) async {
    final r = await _dio.post<Map<String, dynamic>>('$_base/collect', data: {
      'studentId': studentId,
      'invoiceIds': invoiceIds,
      'payments': [
        if (amount > 0) {'method': method, 'amount': amount, 'reference': method == 'Cash' ? null : reference,
          if (method == 'Cheque') ...{'bankName': bankName, 'chequeDate': chequeDate}},
      ],
      'useAdvance': useAdvance,
      'paidOn': paidOn,
      'note': note,
    });
    return CollectedReceipt.fromJson(r.data ?? const {});
  }

  Future<Uint8List> receiptPdf(int id, {bool duplicate = false}) async {
    final r = await _dio.get<List<int>>('$_base/receipts/$id/pdf',
        queryParameters: {'format': 'a4', if (duplicate) 'duplicate': true},
        options: Options(responseType: ResponseType.bytes, receiveTimeout: const Duration(seconds: 60)));
    return Uint8List.fromList(r.data ?? const []);
  }

  // ── Cheques waiting for the bank ──
  static const _cheques = 'school/fee-cheques';

  Future<ChequeList> cheques() async {
    final r = await _dio.get<Map<String, dynamic>>(_cheques);
    return ChequeList.fromJson(r.data ?? const {});
  }

  Future<void> clearCheque(int id, String date) => _dio.post<void>('$_cheques/$id/clear', data: {'date': date});

  Future<void> bounceCheque(int id, String reason, {required bool tellParents}) =>
      _dio.post<void>('$_cheques/$id/bounce', data: {'reason': reason, 'tellParents': tellParents});

  Future<Uint8List> chequeSlip(int id) async {
    final r = await _dio.get<List<int>>('$_cheques/$id/slip',
        queryParameters: {'format': 'a5'},
        options: Options(responseType: ResponseType.bytes, receiveTimeout: const Duration(seconds: 60)));
    return Uint8List.fromList(r.data ?? const []);
  }

  Future<void> cancel(int id, String reason) => _dio.post<void>('$_base/receipts/$id/cancel', data: {'reason': reason});

  Future<FeeDay> day([String? date]) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/day', queryParameters: {if (date != null) 'date': date});
    return FeeDay.fromJson(r.data ?? const {});
  }
}

final feeCollectionRepositoryProvider =
    Provider<FeeCollectionRepository>((ref) => FeeCollectionRepository(ref.watch(dioProvider)));

/// Cheques waiting for the bank (none when it can't be read, e.g. an older server).
final feeChequesProvider = FutureProvider.autoDispose<ChequeList>((ref) => ref.watch(feeCollectionRepositoryProvider).cheques());

final feeDayProvider = FutureProvider.autoDispose<FeeDay>((ref) => ref.watch(feeCollectionRepositoryProvider).day());
