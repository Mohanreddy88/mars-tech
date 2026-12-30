import 'dart:math';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

int _i(dynamic v) => (v as num?)?.toInt() ?? 0;
int? _n(dynamic v) => (v as num?)?.toInt();
double _d(dynamic v) => (v as num?)?.toDouble() ?? 0;
String _s(dynamic v) => v as String? ?? '';
List<T> _list<T>(dynamic v, T Function(Map<String, dynamic>) f) =>
    [for (final x in v as List<dynamic>? ?? const []) f(x as Map<String, dynamic>)];
double _round(double v) => (v * 100).roundToDouble() / 100;

class StoreSize {
  const StoreSize({required this.id, required this.size, required this.price, required this.stock, this.isActive = true, this.waiting = 0, this.low = false});
  final int id;

  /// Empty when the item has no sizes.
  final String size;
  final double price;
  final int stock;
  final bool isActive;

  /// Sold, still to be given.
  final int waiting;
  final bool low;

  factory StoreSize.fromJson(Map<String, dynamic> j) => StoreSize(
        id: _i(j['id']), size: _s(j['size']), price: _d(j['price']), stock: _i(j['stock']), isActive: j['isActive'] as bool? ?? true,
        waiting: _i(j['waiting']), low: j['low'] as bool? ?? false,
      );
}

class StoreItem {
  const StoreItem({required this.id, required this.name, required this.category, required this.price, this.branchId, this.forSale = true, this.isActive = true, this.sizes = const []});
  final int id;
  final int? branchId;
  final String name;
  final String category;
  final double price;

  /// false = the school uses it itself (chalk, paper).
  final bool forSale;
  final bool isActive;
  final List<StoreSize> sizes;

  List<StoreSize> get inUse => [for (final s in sizes) if (s.isActive) s];

  factory StoreItem.fromJson(Map<String, dynamic> j) => StoreItem(
        id: _i(j['id']), branchId: _n(j['branchId']), name: _s(j['name']), category: _s(j['category']), price: _d(j['price']),
        forSale: j['forSale'] as bool? ?? true, isActive: j['isActive'] as bool? ?? true, sizes: _list(j['sizes'], StoreSize.fromJson),
      );
}

/// "Class 3 book set": one tap adds everything.
class StoreSet {
  const StoreSet({required this.id, required this.name, this.branchId, this.lines = const []});
  final int id;
  final int? branchId;
  final String name;

  /// No size = chosen at the counter.
  final List<({int itemId, int? sizeId, int qty})> lines;

  factory StoreSet.fromJson(Map<String, dynamic> j) => StoreSet(
        id: _i(j['id']), branchId: _n(j['branchId']), name: _s(j['name']),
        lines: _list(j['lines'], (l) => (itemId: _i(l['itemId']), sizeId: _n(l['sizeId']), qty: _i(l['qty']))),
      );
}

class StoreSaleLine {
  const StoreSaleLine({required this.id, required this.sizeId, required this.name, required this.qty, required this.price, this.waiting = 0, this.returned = 0});
  final int id;
  final int sizeId;
  final String name;
  final int qty;
  final double price;
  final int waiting;
  final int returned;

  factory StoreSaleLine.fromJson(Map<String, dynamic> j) => StoreSaleLine(
        id: _i(j['id']), sizeId: _i(j['sizeId']), name: _s(j['name']), qty: _i(j['qty']), price: _d(j['price']), waiting: _i(j['waiting']), returned: _i(j['returned']),
      );
}

class StoreSale {
  const StoreSale({required this.id, required this.saleNo, required this.date, required this.person, required this.total, this.lines = const [], this.invoiceNo, this.balance = 0});
  final int id;
  final String saleNo;
  final String date;
  final String person;
  final double total;
  final List<StoreSaleLine> lines;

  /// Set when it was added to the fees; [balance] is what isn't paid of it yet.
  final String? invoiceNo;
  final double balance;

  int get waiting => lines.fold(0, (n, l) => n + l.waiting);

  factory StoreSale.fromJson(Map<String, dynamic> j) {
    final inv = j['invoice'] as Map<String, dynamic>?;
    return StoreSale(
      id: _i(j['id']), saleNo: _s(j['saleNo']), date: _s(j['date']), person: _s(j['person']), total: _d(j['total']), lines: _list(j['lines'], StoreSaleLine.fromJson),
      invoiceNo: inv?['invoiceNo'] as String?, balance: _d(inv?['balance']),
    );
  }
}

/// Who buys; branch, class sets and earlier sales only when opened.
class StoreBuyer {
  const StoreBuyer({required this.kind, required this.id, required this.name, required this.detail, this.branchId, this.setIds = const [], this.sales = const []});

  /// child or staff.
  final String kind;
  final int id;
  final String name;
  final String detail;
  final int? branchId;
  final List<int> setIds;
  final List<StoreSale> sales;

  bool get isChild => kind == 'child';

  factory StoreBuyer.fromJson(Map<String, dynamic> j) => StoreBuyer(
        kind: _s(j['kind']), id: _i(j['id']), name: _s(j['name']), detail: _s(j['detail']), branchId: _n(j['branchId']),
        setIds: [for (final x in j['setIds'] as List<dynamic>? ?? const []) _i(x)], sales: _list(j['sales'], StoreSale.fromJson),
      );
}

typedef StoreWaiting = ({int id, String item, String person, String? className, String date, int qty, int stock});

/// One thing on the counter. [size] is null until it is chosen (a set doesn't know the child's size).
class CartLine {
  CartLine(this.item, this.size, [this.qty = 1]);
  final StoreItem item;
  StoreSize? size;
  int qty;

  double get price => size?.price ?? item.price;

  /// More than on the shelf: given later.
  int get waiting => size == null ? 0 : max(0, qty - size!.stock);
}

double cartTotal(List<CartLine> cart) => _round(cart.fold(0, (sum, l) => sum + l.qty * l.price));

/// Adds one thing; the same size again counts up.
void cartAdd(List<CartLine> cart, StoreItem item, StoreSize? size, [int qty = 1]) {
  final same = size == null ? null : cart.where((l) => l.size?.id == size.id).firstOrNull;
  same != null ? same.qty += qty : cart.add(CartLine(item, size, qty));
}

/// The things of a set that are still sold.
List<CartLine> setLines(StoreSet set, List<StoreItem> items) => [
      for (final l in set.lines)
        if (items.where((i) => i.id == l.itemId && i.isActive && i.forSale && i.inUse.isNotEmpty).firstOrNull case final item?)
          CartLine(item, item.inUse.where((s) => s.id == l.sizeId).firstOrNull ?? (item.inUse.length == 1 ? item.inUse.first : null), l.qty),
    ];

/// The school store (India). Items, prices, sets, returns, stock in, count and reports are on the website.
class StoreRepository {
  StoreRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/store';

  Future<({List<String> methods, List<StoreItem> items, List<StoreSet> sets})> counter() async {
    final r = await Future.wait([_dio.get<dynamic>('$_base/overview'), _dio.get<dynamic>('$_base/items'), _dio.get<dynamic>('$_base/sets')]);
    return (
      methods: [for (final m in (r[0].data as Map<String, dynamic>)['methods'] as List<dynamic>? ?? const []) m as String],
      items: _list(r[1].data, StoreItem.fromJson),
      sets: _list(r[2].data, StoreSet.fromJson),
    );
  }

  Future<List<StoreBuyer>> people(String q) async => _list((await _dio.get<List<dynamic>>('$_base/people', queryParameters: {'q': q})).data, StoreBuyer.fromJson);

  Future<StoreBuyer> buyer(String kind, int id) async => _buyer({'kind': kind, 'id': id});

  /// By a scanned ID card.
  Future<StoreBuyer> scanned(String code) async => _buyer({'code': code});
  Future<StoreBuyer> _buyer(Map<String, dynamic> q) async => StoreBuyer.fromJson((await _dio.get<Map<String, dynamic>>('$_base/buyer', queryParameters: q)).data ?? const {});

  /// [method] null = added to the fees. The same [key] twice is one sale.
  Future<StoreSale> sell(StoreBuyer p, List<CartLine> cart, {required String? method, String? reference, required String key}) async {
    final total = cartTotal(cart);
    final r = await _dio.post<Map<String, dynamic>>('$_base/sales', data: {
      'kind': p.kind, 'personId': p.id, 'toFees': method == null, 'total': total, 'key': key,
      'lines': [for (final l in cart) {'sizeId': l.size!.id, 'qty': l.qty, 'waiting': l.waiting}],
      'money': [if (method != null && total > 0) {'method': method, 'amount': total, 'reference': reference}],
    });
    return StoreSale.fromJson(r.data ?? const {});
  }

  Future<List<StoreWaiting>> waiting() async => _list((await _dio.get<List<dynamic>>('$_base/waiting')).data, (j) => (
        id: _i(j['id']), item: _s(j['item']), person: _s(j['person']), className: j['className'] as String?, date: _s(j['date']), qty: _i(j['qty']), stock: _i(j['stock']),
      ));

  Future<void> give(int lineId, int qty) => _dio.post<dynamic>('$_base/waiting/$lineId/give', data: {'qty': qty});

  Future<Uint8List> receipt(int saleId) async =>
      Uint8List.fromList((await _dio.get<List<int>>('$_base/sales/$saleId/receipt', options: Options(responseType: ResponseType.bytes))).data ?? const []);

  Future<List<StoreSale>> child(int studentId) async => _list((await _dio.get<List<dynamic>>('$_base/child/$studentId')).data, StoreSale.fromJson);
}

final storeRepositoryProvider = Provider<StoreRepository>((ref) => StoreRepository(ref.watch(dioProvider)));
final storeCounterProvider = FutureProvider.autoDispose((ref) => ref.watch(storeRepositoryProvider).counter());
final storeWaitingProvider = FutureProvider.autoDispose<List<StoreWaiting>>((ref) => ref.watch(storeRepositoryProvider).waiting());
final childStoreProvider = FutureProvider.autoDispose.family<List<StoreSale>, int>((ref, id) => ref.watch(storeRepositoryProvider).child(id));
