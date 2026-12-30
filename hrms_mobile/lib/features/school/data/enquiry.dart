import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

int _i(dynamic v) => (v as num?)?.toInt() ?? 0;
String _s(dynamic v) => v as String? ?? '';
List<T> _list<T>(dynamic v, T Function(Map<String, dynamic>) f) =>
    [for (final x in v as List<dynamic>? ?? const []) f(x as Map<String, dynamic>)];
List<String> _strings(dynamic v) => [for (final x in v as List<dynamic>? ?? const []) x as String];

/// An admission enquiry (India). Admission itself, the report and the settings are on the web.
class Enquiry {
  const Enquiry({required this.id, required this.parentName, required this.relation, required this.mobile, required this.classWanted,
      required this.forYear, required this.status, required this.enquiredOn, this.branchId, this.branchName, this.childName, this.dateOfBirth,
      this.presentSchool, this.source, this.notes, this.online = false, this.nextDate, this.late = false, this.handledByUserId,
      this.handledByName, this.lastNote, this.whatsAppText = '', this.createdByName = ''});
  final int id;
  final int? branchId;
  final String? branchName;
  final String parentName;
  final String relation;
  final String mobile;
  final String classWanted;
  final String forYear;
  final String? childName;
  final String? dateOfBirth;
  final String? presentSchool;
  final String? source;
  final String? notes;
  final bool online;
  final String status;
  final String? nextDate;
  final bool late;
  final int? handledByUserId;
  final String? handledByName;
  final String? lastNote;
  final String enquiredOn;
  final String createdByName;

  /// Typed into the parent's WhatsApp chat.
  final String whatsAppText;

  bool get admitted => status == 'Admitted';
  Uri get callUri => Uri(scheme: 'tel', path: mobile);
  Uri get whatsAppUri => Uri.parse('https://wa.me/${mobile.replaceAll(RegExp(r'\D'), '')}?text=${Uri.encodeComponent(whatsAppText)}');

  factory Enquiry.fromJson(Map<String, dynamic> j) => Enquiry(
        id: _i(j['id']),
        branchId: j['branchId'] as int?,
        branchName: j['branchName'] as String?,
        parentName: _s(j['parentName']),
        relation: _s(j['relation']),
        mobile: _s(j['mobile']),
        classWanted: _s(j['classWanted']),
        forYear: _s(j['forYear']),
        childName: j['childName'] as String?,
        dateOfBirth: j['dateOfBirth'] as String?,
        presentSchool: j['presentSchool'] as String?,
        source: j['source'] as String?,
        notes: j['notes'] as String?,
        online: j['online'] == true,
        status: _s(j['status']),
        nextDate: j['nextDate'] as String?,
        late: j['late'] == true,
        handledByUserId: j['handledByUserId'] as int?,
        handledByName: j['handledByName'] as String?,
        lastNote: j['lastNote'] as String?,
        enquiredOn: _s(j['enquiredOn']),
        createdByName: _s(j['createdByName']),
        whatsAppText: _s(j['whatsAppText']),
      );
}

String enquiryStatusLabel(String s) => switch (s) { 'FollowingUp' => 'Following up', 'NotJoining' => 'Not joining', _ => s };

class EnquiryList {
  const EnquiryList({required this.today, required this.rows, required this.toCall, required this.open, required this.more});
  final String today;
  final List<Enquiry> rows;
  final int toCall;
  final int open;
  final bool more;

  factory EnquiryList.fromJson(Map<String, dynamic> j) {
    final c = j['counts'] as Map<String, dynamic>? ?? const {};
    return EnquiryList(today: _s(j['today']), rows: _list(j['rows'], Enquiry.fromJson), toCall: _i(c['today']), open: _i(c['open']), more: j['more'] == true);
  }
}

typedef EnquiryPerson = ({int userId, String name, int? branchId});

class EnquiryOptions {
  const EnquiryOptions({required this.me, required this.isAdmin, required this.today, required this.nextCall, required this.years,
      required this.usualYear, required this.classes, required this.branches, required this.sources, required this.reasons,
      required this.relations, required this.people});
  final int me;
  final bool isAdmin;
  final String today;
  final String nextCall;
  final List<String> years;
  final String usualYear;
  final List<({int? branchId, String name})> classes;

  /// To choose from; empty without branches, or when this login works in one.
  final List<({int id, String name})> branches;
  final List<String> sources;
  final List<String> reasons;
  final List<String> relations;
  final List<EnquiryPerson> people;

  /// The classes of a branch (all of them when there is no branch to choose), each once.
  List<String> classesFor(int? branchId) =>
      {for (final c in classes) if (branches.isEmpty || c.branchId == branchId) c.name}.toList();

  List<EnquiryPerson> peopleFor(int? branchId) =>
      [for (final p in people) if (branches.isEmpty || p.branchId == null || p.branchId == branchId) p];

  factory EnquiryOptions.fromJson(Map<String, dynamic> j) => EnquiryOptions(
        me: _i(j['me']),
        isAdmin: j['isAdmin'] == true,
        today: _s(j['today']),
        nextCall: _s(j['nextCall']),
        years: _strings(j['years']),
        usualYear: _s(j['usualYear']),
        classes: _list(j['classes'], (x) => (branchId: x['branchId'] as int?, name: _s(x['name']))),
        branches: _list(j['branches'], (x) => (id: _i(x['id']), name: _s(x['name']))),
        sources: _strings(j['sources']),
        reasons: _strings(j['reasons']),
        relations: _strings(j['relations']),
        people: _list(j['people'], (x) => (userId: _i(x['userId']), name: _s(x['name']), branchId: x['branchId'] as int?)),
      );
}

/// One line of the history; [at] is school time, "yyyy-MM-dd HH:mm".
typedef EnquiryLine = ({String note, String status, String? nextDate, String byName, String at});

class EnquiryDetail {
  const EnquiryDetail({required this.enquiry, required this.history, required this.children});
  final Enquiry enquiry;
  final List<EnquiryLine> history;

  /// Children in the school whose parent has this mobile: "Bilal, 3rd-A".
  final List<String> children;

  factory EnquiryDetail.fromJson(Map<String, dynamic> j) => EnquiryDetail(
        enquiry: Enquiry.fromJson(j['enquiry'] as Map<String, dynamic>),
        history: _list(j['history'], (x) => (note: _s(x['note']), status: _s(x['status']), nextDate: x['nextDate'] as String?,
            byName: _s(x['byName']), at: _s(x['at']))),
        children: _list(j['children'], _childLine),
      );
}

String _childLine(Map<String, dynamic> x) => '${_s(x['fullName'])}, ${x['className'] ?? 'no class yet'}';

/// Errors come out as Dio errors; screens show them with ApiException.from.
class EnquiryRepository {
  EnquiryRepository(this._dio);
  final Dio _dio;
  static const _base = 'school/enquiries';

  Future<EnquiryList> list(String view, String q) async {
    final r = await _dio.get<Map<String, dynamic>>(_base, queryParameters: {'view': view, if (q.isNotEmpty) 'q': q});
    return EnquiryList.fromJson(r.data ?? const {});
  }

  Future<EnquiryOptions> options() async =>
      EnquiryOptions.fromJson((await _dio.get<Map<String, dynamic>>('$_base/options')).data ?? const {});

  Future<EnquiryDetail> get(int id) async => EnquiryDetail.fromJson((await _dio.get<Map<String, dynamic>>('$_base/$id')).data!);

  /// Who already has this mobile, one line each.
  Future<List<String>> check(String mobile, int? exceptId) async {
    final r = await _dio.get<Map<String, dynamic>>('$_base/check', queryParameters: {'mobile': mobile, if (exceptId != null) 'exceptId': exceptId});
    return [
      ..._list(r.data?['children'], (x) => 'In the school: ${_childLine(x)}'),
      ..._list(r.data?['enquiries'], (x) => 'Enquiry: ${_s(x['parentName'])}${x['childName'] == null ? '' : ' for ${x['childName']}'}, '
          '${_s(x['classWanted'])} (${enquiryStatusLabel(_s(x['status']))})'),
    ];
  }

  Future<void> save(int? id, Map<String, dynamic> data) =>
      id == null ? _dio.post<dynamic>(_base, data: data) : _dio.put<dynamic>('$_base/$id', data: data);

  Future<void> followUp(int id, {required String status, required String note, String? nextDate, String? reason}) =>
      _dio.post<dynamic>('$_base/$id/follow-ups', data: {'status': status, 'note': note, 'nextDate': nextDate, 'reason': reason});
}

final enquiryRepositoryProvider = Provider<EnquiryRepository>((ref) => EnquiryRepository(ref.watch(dioProvider)));

final enquiryListProvider = FutureProvider.autoDispose.family<EnquiryList, ({String view, String q})>(
    (ref, a) => ref.watch(enquiryRepositoryProvider).list(a.view, a.q));

final enquiryOptionsProvider = FutureProvider.autoDispose<EnquiryOptions>((ref) => ref.watch(enquiryRepositoryProvider).options());

final enquiryProvider = FutureProvider.autoDispose.family<EnquiryDetail, int>((ref, id) => ref.watch(enquiryRepositoryProvider).get(id));
