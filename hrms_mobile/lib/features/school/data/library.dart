import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/api_exception.dart';

int _i(dynamic v) => (v as num?)?.toInt() ?? 0;
String _s(dynamic v) => v as String? ?? '';
List<T> _list<T>(dynamic v, T Function(Map<String, dynamic>) f) =>
    [for (final x in v as List<dynamic>? ?? const []) f(x as Map<String, dynamic>)];

/// A book given out.
class LibraryLoan {
  const LibraryLoan({required this.id, required this.title, required this.accessionNo, required this.person, required this.dueOn, this.author,
      this.className, this.personKind, this.personId, this.givenOn = '', this.daysLate = 0});
  final int id;
  final String title;
  final String accessionNo;
  final String person;
  final String? author;
  final String? className;

  /// child or staff.
  final String? personKind;
  final int? personId;
  final String givenOn;
  final String dueOn;
  final int daysLate;

  String get lateText => daysLate == 1 ? '1 day late' : '$daysLate days late';

  factory LibraryLoan.fromJson(Map<String, dynamic> j) => LibraryLoan(
        id: _i(j['id']), title: _s(j['title']), accessionNo: _s(j['accessionNo']), person: _s(j['person']), author: j['author'] as String?,
        className: j['className'] as String?, personKind: j['personKind'] as String?, personId: (j['personId'] as num?)?.toInt(),
        givenOn: _s(j['givenOn']), dueOn: _s(j['dueOn']), daysLate: _i(j['daysLate']),
      );
}

/// A child or staff member; the books and limits only when opened.
class LibraryPerson {
  const LibraryPerson({required this.kind, required this.id, required this.name, required this.detail, this.most = 0, this.dueOn = '',
      this.loans = const [], this.reserved = const []});
  final String kind;
  final int id;
  final String name;
  final String detail;

  /// Books at a time.
  final int most;

  /// The return date of a book given today.
  final String dueOn;
  final List<LibraryLoan> loans;
  final List<String> reserved;

  bool isSame(LibraryLoan l) => l.personKind == kind && l.personId == id;

  factory LibraryPerson.fromJson(Map<String, dynamic> j) => LibraryPerson(
        kind: _s(j['kind']), id: _i(j['id']), name: _s(j['name']), detail: _s(j['detail']), most: _i(j['most']), dueOn: _s(j['dueOn']),
        loans: _list(j['loans'], LibraryLoan.fromJson), reserved: [for (final r in j['reserved'] as List<dynamic>? ?? const []) r as String],
      );
}

/// One copy of a book, as scanned.
class LibraryCopy {
  const LibraryCopy({required this.id, required this.title, required this.accessionNo, required this.status, this.author, this.shelf, this.loan, this.waiting = const []});
  final int id;
  final String title;
  final String accessionNo;

  /// In, Out, Lost, Damaged or Withdrawn.
  final String status;
  final String? author;
  final String? shelf;
  final LibraryLoan? loan;

  /// Who reserved it, the next one first.
  final List<String> waiting;

  String get statusText => switch (status) { 'In' => 'In the library', 'Out' => 'Given out', _ => status };

  factory LibraryCopy.fromJson(Map<String, dynamic> j) => LibraryCopy(
        id: _i(j['id']), title: _s(j['title']), accessionNo: _s(j['accessionNo']), status: _s(j['status']), author: j['author'] as String?, shelf: j['shelf'] as String?,
        loan: j['loan'] == null ? null : LibraryLoan.fromJson(j['loan'] as Map<String, dynamic>),
        waiting: [for (final w in j['waiting'] as List<dynamic>? ?? const []) w as String],
      );
}

class LibraryBook {
  const LibraryBook({required this.id, required this.title, this.author, this.shelf, this.category, this.copies = 0, this.free = 0});
  final int id;
  final String title;
  final String? author;
  final String? shelf;
  final String? category;
  final int copies;

  /// Copies in the library now.
  final int free;

  factory LibraryBook.fromJson(Map<String, dynamic> j) => LibraryBook(
        id: _i(j['id']), title: _s(j['title']), author: j['author'] as String?, shelf: j['shelf'] as String?, category: j['category'] as String?,
        copies: _i(j['copies']), free: _i(j['free']),
      );
}

/// What a reader has at home and had before.
class ReaderBooks {
  const ReaderBooks({this.now = const [], this.before = const []});
  final List<LibraryLoan> now;
  final List<({String title, String? author, String returnedOn})> before;

  factory ReaderBooks.fromJson(Map<String, dynamic> j) => ReaderBooks(
        now: _list(j['now'], LibraryLoan.fromJson),
        before: _list(j['before'], (b) => (title: _s(b['title']), author: b['author'] as String?, returnedOn: _s(b['returnedOn']))),
      );
}

typedef ClassReader = ({int id, String name, List<LibraryLoan> loans});
typedef BookReturned = ({String title, String person, int daysLate, String? keepFor});

/// The librarian may still give the book after saying yes (over the limit, or reserved for someone else).
class ConfirmGive implements Exception {
  const ConfirmGive(this.message);
  final String message;
}

/// The school library (India). Adding books, import, labels, stock check, reports and settings are on the website.
class LibraryRepository {
  LibraryRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/library';

  Future<List<LibraryPerson>> people(String q) async =>
      _list((await _dio.get<List<dynamic>>('$_base/people', queryParameters: {'q': q})).data, LibraryPerson.fromJson);

  Future<LibraryPerson> person(String kind, int id) async =>
      LibraryPerson.fromJson((await _dio.get<Map<String, dynamic>>('$_base/person', queryParameters: {'kind': kind, 'id': id})).data ?? const {});

  /// What a scanned or typed code is. [want]: 'book' or 'person', what a plain number means first.
  Future<({LibraryPerson? person, LibraryCopy? copy})> scan(String code, String want) async {
    final d = (await _dio.get<Map<String, dynamic>>('$_base/scan', queryParameters: {'code': code, 'want': want})).data ?? const {};
    final p = d['person'] as Map<String, dynamic>?, c = d['copy'] as Map<String, dynamic>?;
    return (person: p == null ? null : LibraryPerson.fromJson(p), copy: c == null ? null : LibraryCopy.fromJson(c));
  }

  /// Throws [ConfirmGive] when the librarian should say yes first.
  Future<LibraryPerson> give(int copyId, LibraryPerson p, {bool confirm = false}) async {
    try {
      final r = await _dio.post<Map<String, dynamic>>('$_base/give', data: {'copyId': copyId, 'kind': p.kind, 'personId': p.id, 'confirm': confirm});
      return LibraryPerson.fromJson(r.data ?? const {});
    } on DioException catch (e) {
      final d = e.response?.data;
      if (d is Map && d['confirm'] == true) throw ConfirmGive(ApiException.from(e).message);
      rethrow;
    }
  }

  Future<BookReturned> takeBack(int loanId) async {
    final d = (await _dio.post<Map<String, dynamic>>('$_base/loans/$loanId/return')).data ?? const {};
    return (title: _s(d['title']), person: _s(d['person']), daysLate: _i(d['daysLate']), keepFor: d['keepFor'] as String?);
  }

  Future<LibraryLoan> renew(int loanId) async => LibraryLoan.fromJson((await _dio.post<Map<String, dynamic>>('$_base/loans/$loanId/renew')).data ?? const {});

  /// The first page of what was found; [total] says how many there are.
  Future<({int total, List<LibraryBook> rows})> books(String q) async {
    final d = (await _dio.get<Map<String, dynamic>>('$_base/books', queryParameters: {if (q.isNotEmpty) 'q': q})).data ?? const {};
    return (total: _i(d['total']), rows: _list(d['rows'], LibraryBook.fromJson));
  }

  /// Every copy of a book and who has it.
  Future<List<LibraryCopy>> copies(int bookId) async {
    final d = (await _dio.get<Map<String, dynamic>>('$_base/books/$bookId')).data ?? const {};
    return _list(d['copies'], LibraryCopy.fromJson);
  }

  Future<ReaderBooks> child(int studentId) async => ReaderBooks.fromJson((await _dio.get<Map<String, dynamic>>('$_base/child/$studentId')).data ?? const {});
  Future<ReaderBooks> mine() async => ReaderBooks.fromJson((await _dio.get<Map<String, dynamic>>('$_base/mine')).data ?? const {});

  /// The children of a class with the books they have (class teachers: their own classes).
  Future<List<ClassReader>> classBooks(int classId) async => _list((await _dio.get<List<dynamic>>('$_base/class/$classId')).data,
      (j) => (id: _i(j['id']), name: _s(j['fullName']), loans: _list(j['loans'], LibraryLoan.fromJson)));
}

final libraryRepositoryProvider = Provider<LibraryRepository>((ref) => LibraryRepository(ref.watch(dioProvider)));
final childLibraryProvider = FutureProvider.autoDispose.family<ReaderBooks, int>((ref, id) => ref.watch(libraryRepositoryProvider).child(id));
final myLibraryProvider = FutureProvider.autoDispose<ReaderBooks>((ref) => ref.watch(libraryRepositoryProvider).mine());
final classLibraryProvider = FutureProvider.autoDispose.family<List<ClassReader>, int>((ref, id) => ref.watch(libraryRepositoryProvider).classBooks(id));
final libraryCopiesProvider = FutureProvider.autoDispose.family<List<LibraryCopy>, int>((ref, id) => ref.watch(libraryRepositoryProvider).copies(id));
final libraryBooksProvider = FutureProvider.autoDispose.family<({int total, List<LibraryBook> rows}), String>((ref, q) => ref.watch(libraryRepositoryProvider).books(q));
