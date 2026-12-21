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

class FeeStudent {
  const FeeStudent({required this.id, required this.fullName, this.admissionNo, this.className, required this.parents,
      required this.totals, required this.due, required this.advance, required this.receipts, required this.today,
      required this.methods, this.gender, this.photoUpdatedAt});
  final int id;
  final String fullName;
  final String? admissionNo;
  final String? className;
  final String? gender;
  final String? photoUpdatedAt;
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
      today: j['today'] as String? ?? '',
      methods: (j['methods'] as List? ?? const []).whereType<String>().toList(),
    );
  }
}

class CollectedReceipt {
  const CollectedReceipt({required this.id, required this.receiptNo, required this.amount, required this.advanceUsed,
      required this.advanceAdded, required this.paidFor});
  final int id;
  final String receiptNo;
  final double amount;
  final double advanceUsed;
  final double advanceAdded;
  final String? paidFor;
  factory CollectedReceipt.fromJson(Map<String, dynamic> j) => CollectedReceipt(
        id: _i(j['id']),
        receiptNo: j['receiptNo'] as String? ?? '',
        amount: _d(j['amountReceived']),
        advanceUsed: _d(j['advanceUsed']),
        advanceAdded: _d(j['advanceAdded']),
        paidFor: _s(j['paidFor']),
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
    required bool useAdvance,
    required String paidOn,
    String? note,
  }) async {
    final r = await _dio.post<Map<String, dynamic>>('$_base/collect', data: {
      'studentId': studentId,
      'invoiceIds': invoiceIds,
      'payments': [
        if (amount > 0) {'method': method, 'amount': amount, 'reference': method == 'Cash' ? null : reference},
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

  Future<void> cancel(int id, String reason) => _dio.post<void>('$_base/receipts/$id/cancel', data: {'reason': reason});

  Future<FeeDay> day([String? date]) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/day', queryParameters: {if (date != null) 'date': date});
    return FeeDay.fromJson(r.data ?? const {});
  }
}

final feeCollectionRepositoryProvider =
    Provider<FeeCollectionRepository>((ref) => FeeCollectionRepository(ref.watch(dioProvider)));

final feeDayProvider = FutureProvider.autoDispose<FeeDay>((ref) => ref.watch(feeCollectionRepositoryProvider).day());
