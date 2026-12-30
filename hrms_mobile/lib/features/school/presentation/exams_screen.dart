import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/utils/formatters.dart';
import '../../../core/widgets/error_view.dart';
import '../data/exams.dart';
import 'school_avatar.dart';
import 'school_widgets.dart';

/// Marks & Results (India schools): admins and class teachers enter each subject's marks for
/// their classes (subject teachers: only their own subjects), the attendance and co-curricular grades, see the class results, write the remark for the progress card and open the
/// progress cards, hall tickets and date sheet (PDF). Exams are set up on the website.
class ExamsScreen extends ConsumerStatefulWidget {
  const ExamsScreen({super.key});

  @override
  ConsumerState<ExamsScreen> createState() => _ExamsScreenState();
}

class _ExamsScreenState extends ConsumerState<ExamsScreen> {
  int? _classId;
  int? _examId;
  /// The Enter marks tab has unsaved marks (asked before changing class / exam).
  bool _marksDirty = false;

  Future<bool> _okToLeave() async {
    if (!_marksDirty) return true;
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Discard your changes?'),
        content: const Text("What you typed hasn't been saved."),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Keep editing')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Discard')),
        ],
      ),
    );
    if (ok == true) _marksDirty = false;
    return ok == true;
  }

  @override
  Widget build(BuildContext context) {
    final mine = ref.watch(myExamsProvider);
    // A subject teacher only enters marks: no results
    final results = mine.valueOrNull?.classes.any((c) => c.full) ?? true;
    return DefaultTabController(
      key: ValueKey(results),
      length: results ? 2 : 1,
      child: Scaffold(
        appBar: AppBar(
          title: Text(results ? 'Marks & Results' : 'Marks'),
          bottom: results ? const TabBar(tabs: [Tab(text: 'Enter marks'), Tab(text: 'Results')]) : null,
        ),
        body: mine.when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(myExamsProvider)),
          data: (m) {
            final note = m.unmatched.isEmpty
                ? null
                : "${m.unmatched.join(', ')}: no exam subject has this name. Ask the office to use the same name in the timetable and the exam subjects.";
            if (m.yearName == null || m.exams.isEmpty || m.classes.isEmpty) {
              return _Empty(
                icon: Icons.fact_check_outlined,
                title: 'No exams to enter yet',
                text: m.isAdmin
                    ? "Set up this year's subjects and exams on the website (School → Exams)."
                    : note ?? "The office hasn't set up exams for your classes yet.",
              );
            }
            final classId = m.classes.any((c) => c.id == _classId) ? _classId! : m.classes.first.id;
            final cls = m.classes.firstWhere((c) => c.id == classId);
            final exams = m.examsOf(classId);
            final examId = exams.any((e) => e.id == _examId) ? _examId : (exams.isEmpty ? null : exams.last.id);
            final exam = exams.where((e) => e.id == examId).firstOrNull;
            return Column(children: [
              _Pickers(
                mine: m,
                classId: classId,
                exam: exam,
                exams: exams,
                onClass: (id) async {
                  if (id != classId && await _okToLeave()) setState(() { _classId = id; _examId = null; });
                },
                onExam: (id) async {
                  if (id != examId && await _okToLeave()) setState(() => _examId = id);
                },
              ),
              if (note != null)
                Padding(
                  padding: const EdgeInsets.fromLTRB(16, 0, 16, 10),
                  child: Text(note, style: Theme.of(context).textTheme.bodySmall),
                ),
              const Divider(height: 1),
              Expanded(
                child: exam == null
                    ? const _Empty(icon: Icons.event_busy_outlined, title: 'No exam for this class',
                        text: 'This class doesn\'t sit any exam this year yet.')
                    : TabBarView(children: [
                        _EnterMarks(
                          key: ValueKey('m-$classId-${exam.id}'),
                          exam: exam,
                          classId: classId,
                          subjects: m.subjectsOf(classId),
                          full: cls.full,
                          areas: cls.areas,
                          onDirty: (d) => _marksDirty = d,
                        ),
                        if (results)
                          cls.full
                              ? _Results(key: ValueKey('r-$classId-${exam.id}'), exam: exam, classId: classId, className: cls.name)
                              : const _Empty(icon: Icons.bar_chart_outlined, title: 'No results for this class',
                                  text: 'You enter the marks of your subject here. The class teacher and the office see the results.'),
                      ]),
              ),
            ]);
          },
        ),
      ),
    );
  }
}

class _Pickers extends StatelessWidget {
  const _Pickers({required this.mine, required this.classId, required this.exam, required this.exams,
      required this.onClass, required this.onExam});
  final MyExams mine;
  final int classId;
  final ExamInfo? exam;
  final List<ExamInfo> exams;
  final ValueChanged<int> onClass;
  final ValueChanged<int> onExam;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(12, 10, 12, 10),
      child: Row(children: [
        Expanded(
          child: DropdownButtonFormField<int>(
            value: classId,
            isExpanded: true,
            decoration: const InputDecoration(labelText: 'Class', isDense: true, border: OutlineInputBorder()),
            items: [for (final c in mine.classes) DropdownMenuItem(value: c.id, child: Text(c.name, overflow: TextOverflow.ellipsis))],
            onChanged: (v) => v == null ? null : onClass(v),
          ),
        ),
        const SizedBox(width: 10),
        Expanded(
          child: DropdownButtonFormField<int>(
            value: exam?.id,
            isExpanded: true,
            decoration: InputDecoration(labelText: 'Exam (${mine.yearName})', isDense: true, border: const OutlineInputBorder()),
            items: [
              for (final e in exams)
                DropdownMenuItem(value: e.id, child: Text('${e.name}${e.isLocked ? ' 🔒' : ''}', overflow: TextOverflow.ellipsis)),
            ],
            onChanged: (v) => v == null ? null : onExam(v),
          ),
        ),
      ]),
    );
  }
}

// ── Enter marks ───────────────────────────────────────────────────────────

class _EnterMarks extends ConsumerStatefulWidget {
  const _EnterMarks({super.key, required this.exam, required this.classId, required this.subjects, required this.onDirty,
      required this.full, required this.areas});
  /// The whole class (attendance too), not just a subject teacher's own subjects.
  final bool full;
  /// Shows the "Co-curricular" chip.
  final bool areas;
  final ExamInfo exam;
  final int classId;
  final List<ClassSubject> subjects;
  final ValueChanged<bool> onDirty;

  @override
  ConsumerState<_EnterMarks> createState() => _EnterMarksState();
}

class _EnterMarksState extends ConsumerState<_EnterMarks> with AutomaticKeepAliveClientMixin {
  /// The "Attendance" chip beside the subjects (days present / working days for the progress card).
  static const _attendanceId = -1;
  /// The "Co-curricular" chip: letter grades (Art, Sports, Behaviour …), one area at a time.
  static const _areasId = -2;

  int? _subjectId;
  MarkSheet? _sheet;
  AttendanceSheet? _days;
  AreaSheet? _areas;
  int _area = 0;
  final _present = <int, TextEditingController>{};
  final _working = <int, TextEditingController>{};
  final _classDays = TextEditingController();
  Object? _error;
  bool _loading = false;
  bool _saving = false;
  final _controllers = <int, TextEditingController>{};
  final _focus = <int, FocusNode>{};

  @override
  bool get wantKeepAlive => true;

  @override
  void initState() {
    super.initState();
    if (widget.subjects.isNotEmpty) {
      _load(widget.subjects.first.subjectId);
    } else if (widget.areas) {
      _load(_areasId);
    }
  }

  @override
  void dispose() {
    for (final c in [..._controllers.values, ..._present.values, ..._working.values, _classDays]) {
      c.dispose();
    }
    for (final f in _focus.values) {
      f.dispose();
    }
    super.dispose();
  }

  bool get _onAttendance => _subjectId == _attendanceId;
  bool get _onAreas => _subjectId == _areasId;
  bool get _dirty => _onAreas
      ? _areas?.rows.any((r) => r.changed.isNotEmpty) ?? false
      : _onAttendance
      ? _days?.rows.any((r) => r.changed) ?? false
      : _sheet?.rows.any((r) => r.changed) ?? false;

  void _changed() {
    widget.onDirty(_dirty);
    setState(() {});
  }

  Future<void> _load(int subjectId) async {
    setState(() { _subjectId = subjectId; _loading = true; _error = null; });
    if (subjectId == _attendanceId) return _loadAttendance();
    if (subjectId == _areasId) return _loadAreas();
    try {
      final s = await ref.read(examsRepositoryProvider).marks(widget.exam.id, widget.classId, subjectId);
      if (!mounted || _subjectId != subjectId) return; // another subject was picked meanwhile
      for (final c in _controllers.values) {
        c.dispose();
      }
      _controllers.clear();
      for (final r in s.rows) {
        _controllers[r.studentId] = TextEditingController(text: marksText(r.marks));
        _focus.putIfAbsent(r.studentId, FocusNode.new);
      }
      setState(() { _sheet = s; _loading = false; });
      widget.onDirty(false);
    } catch (e) {
      if (mounted && _subjectId == subjectId) setState(() { _error = e; _loading = false; });
    }
  }

  Future<void> _loadAttendance() async {
    try {
      final d = await ref.read(examsRepositoryProvider).attendance(widget.exam.id, widget.classId);
      if (!mounted || !_onAttendance) return;
      for (final c in [..._present.values, ..._working.values]) {
        c.dispose();
      }
      _present.clear();
      _working.clear();
      _classDays.clear();
      for (final r in d.rows) {
        _present[r.studentId] = TextEditingController(text: r.present?.toString() ?? '');
        _working[r.studentId] = TextEditingController(text: r.working?.toString() ?? '');
        _focus.putIfAbsent(r.studentId, FocusNode.new);
      }
      setState(() { _days = d; _loading = false; });
      widget.onDirty(false);
    } catch (e) {
      if (mounted && _onAttendance) setState(() { _error = e; _loading = false; });
    }
  }

  Future<void> _loadAreas() async {
    try {
      final d = await ref.read(examsRepositoryProvider).areaGrades(widget.exam.id, widget.classId);
      if (!mounted || !_onAreas) return;
      setState(() {
        _areas = d;
        _loading = false;
        if (_area >= d.areas.length) _area = 0;
      });
      widget.onDirty(false);
    } catch (e) {
      if (mounted && _onAreas) setState(() { _error = e; _loading = false; });
    }
  }

  Future<bool> _saveAreas() async {
    final d = _areas;
    if (d == null) return false;
    final sent = d.rows.where((r) => r.changed.isNotEmpty).toList();
    setState(() => _saving = true);
    final ok = await attempt(context,
        () => ref.read(examsRepositoryProvider).saveAreaGrades(widget.exam.id, widget.classId, sent), done: 'Grades saved');
    if (ok) {
      for (final r in sent) {
        r.saved = Map.of(r.grades);
      }
      widget.onDirty(false);
    }
    if (mounted) setState(() => _saving = false);
    return ok;
  }

  void _fillWorkingDays() {
    final n = int.tryParse(_classDays.text.trim());
    if (n == null || n < 1 || n > AttendanceRow.maxDays) {
      toast(context, 'Working days is a number from 1 to ${AttendanceRow.maxDays}.', error: true);
      return;
    }
    FocusScope.of(context).unfocus();
    for (final r in _days?.rows ?? const <AttendanceRow>[]) {
      r.working = n;
      _working[r.studentId]?.text = '$n';
    }
    _changed();
  }

  Future<bool> _saveAttendance() async {
    final d = _days;
    if (d == null) return false;
    if (d.rows.any((r) => r.problem != null)) {
      toast(context, 'Fix the attendance shown in red first.', error: true);
      return false;
    }
    final sent = d.rows.where((r) => r.changed).toList();
    final waiting = d.rows.where((r) => r.waitingForPresent).length;
    setState(() => _saving = true);
    final ok = await attempt(context,
        () => ref.read(examsRepositoryProvider).saveAttendance(widget.exam.id, widget.classId, sent),
        done: waiting == 0 ? 'Attendance saved' : 'Attendance saved. $waiting without days present not saved.');
    if (ok) {
      for (final r in sent) {
        r.savedPresent = r.present;
        r.savedWorking = r.working;
      }
      widget.onDirty(false);
    }
    if (mounted) setState(() => _saving = false);
    return ok;
  }

  Future<void> _pickSubject(int id) async {
    if (id == _subjectId) return;
    if (_dirty) {
      final ok = await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: Text(_onAreas ? 'Save the grades first?' : _onAttendance ? 'Save the attendance first?' : 'Save the marks first?'),
          content: Text(_onAreas
              ? "The grades you chose haven't been saved."
              : _onAttendance
              ? "The attendance you typed hasn't been saved."
              : "The marks you typed for this subject haven't been saved."),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Discard')),
            FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Save')),
          ],
        ),
      );
      if (ok == null) return;
      if (ok && !await _save()) return;
    }
    await _load(id);
  }

  String? _invalid(MarkRow r, double max) {
    if (r.absent) return null;
    final text = _controllers[r.studentId]?.text.trim() ?? '';
    if (text.isEmpty) return null;
    final v = double.tryParse(text);
    if (v == null || v < 0 || v > max) return '0 – ${marksText(max)}';
    if ((v * 100).roundToDouble() != v * 100) return 'Up to 2 decimals';
    return null;
  }

  Future<bool> _save() async {
    if (_onAttendance) return _saveAttendance();
    if (_onAreas) return _saveAreas();
    final s = _sheet;
    if (s == null || _subjectId == null) return false;
    if (s.rows.any((r) => _invalid(r, s.maxMarks) != null)) {
      toast(context, 'Fix the marks shown in red first.', error: true);
      return false;
    }
    setState(() => _saving = true);
    final ok = await attempt(context, () => ref.read(examsRepositoryProvider).saveMarks(widget.exam.id, widget.classId, _subjectId!, s.rows),
        done: 'Marks saved');
    if (ok) {
      for (final r in s.rows) {
        r.savedMarks = r.marks;
        r.savedAbsent = r.absent;
      }
      widget.onDirty(false);
    }
    if (mounted) setState(() => _saving = false);
    return ok;
  }

  @override
  Widget build(BuildContext context) {
    super.build(context);
    final theme = Theme.of(context);
    if (widget.subjects.isEmpty && !widget.areas) {
      return const _Empty(icon: Icons.menu_book_outlined, title: 'No subjects yet',
          text: 'Add the subjects this class takes on the website (School → Exams → Subjects).');
    }
    final s = _sheet;
    return Column(children: [
      SizedBox(
        height: 52,
        child: ListView(
          scrollDirection: Axis.horizontal,
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
          children: [
            if (widget.full) Padding(
              padding: const EdgeInsets.only(right: 8),
              child: ChoiceChip(
                avatar: _onAttendance ? null : const Icon(Icons.event_available_outlined, size: 18),
                label: const Text('Attendance'),
                selected: _onAttendance,
                onSelected: _saving ? null : (_) => _pickSubject(_attendanceId),
              ),
            ),
            if (widget.areas) Padding(
              padding: const EdgeInsets.only(right: 8),
              child: ChoiceChip(
                avatar: _onAreas ? null : const Icon(Icons.palette_outlined, size: 18),
                label: const Text('Co-curricular'),
                selected: _onAreas,
                onSelected: _saving ? null : (_) => _pickSubject(_areasId),
              ),
            ),
            for (final sub in widget.subjects)
              Padding(
                padding: const EdgeInsets.only(right: 8),
                child: ChoiceChip(
                  label: Text(sub.name),
                  selected: sub.subjectId == _subjectId,
                  onSelected: _saving ? null : (_) => _pickSubject(sub.subjectId),
                ),
              ),
          ],
        ),
      ),
      if (_loading)
        const Expanded(child: Center(child: CircularProgressIndicator()))
      else if (_error != null)
        Expanded(child: ErrorView(error: _error!, onRetry: () => _load(_subjectId!)))
      else if (_onAttendance) ...[
        if (_days != null) ..._attendance(theme, _days!),
      ] else if (_onAreas) ...[
        if (_areas != null) ..._areaGrades(theme, _areas!),
      ] else if (s != null) ...[
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 0, 16, 6),
          child: Row(children: [
            Expanded(
              child: Text('Out of ${marksText(s.maxMarks)} · ${s.rows.where((r) => r.entered).length} of ${s.rows.length} entered',
                  style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
            ),
            if (s.isLocked) const Pill('Closed — results are final', tone: PillTone.warn),
          ]),
        ),
        Expanded(
          child: s.rows.isEmpty
              ? const _Empty(icon: Icons.groups_outlined, title: 'No children in this class', text: '')
              : ListView.separated(
                  padding: const EdgeInsets.fromLTRB(12, 0, 12, 96),
                  itemCount: s.rows.length,
                  separatorBuilder: (_, __) => const Divider(height: 1),
                  itemBuilder: (context, i) {
                    final r = s.rows[i];
                    final error = _invalid(r, s.maxMarks);
                    return Padding(
                      padding: const EdgeInsets.symmetric(vertical: 6),
                      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                        SizedBox(
                          width: 34,
                          child: Padding(
                            padding: const EdgeInsets.only(top: 12),
                            child: Text(r.roll?.toString() ?? '—', style: theme.textTheme.bodySmall),
                          ),
                        ),
                        Padding(
                          padding: const EdgeInsets.only(top: 4, right: 10),
                          child: SchoolAvatar(kind: 'students', id: r.studentId, version: r.photoUpdatedAt, name: r.name, gender: r.gender, radius: 16),
                        ),
                        Expanded(
                          child: Padding(
                            padding: const EdgeInsets.only(top: 4),
                            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                              Text(r.name, style: const TextStyle(fontWeight: FontWeight.w600)),
                              if (r.admissionNo != null)
                                Text('#${r.admissionNo}', style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
                            ]),
                          ),
                        ),
                        SizedBox(
                          width: 118,
                          child: TextField(
                            controller: _controllers[r.studentId],
                            focusNode: _focus[r.studentId],
                            enabled: !r.absent && !s.isLocked,
                            keyboardType: const TextInputType.numberWithOptions(decimal: true),
                            inputFormatters: [FilteringTextInputFormatter.allow(RegExp(r'[0-9.]'))],
                            textInputAction: i == s.rows.length - 1 ? TextInputAction.done : TextInputAction.next,
                            onSubmitted: (_) {
                              if (i < s.rows.length - 1) _focus[s.rows[i + 1].studentId]?.requestFocus();
                            },
                            decoration: InputDecoration(
                              isDense: true,
                              border: const OutlineInputBorder(),
                              hintText: r.absent ? 'AB' : '–',
                              suffixText: '/${marksText(s.maxMarks)}',
                              suffixStyle: Theme.of(context).textTheme.bodySmall,
                              contentPadding: const EdgeInsets.symmetric(horizontal: 10, vertical: 12),
                              errorText: error,
                              errorMaxLines: 2,
                            ),
                            onChanged: (t) {
                              r.marks = double.tryParse(t.trim());
                              _changed();
                            },
                          ),
                        ),
                        const SizedBox(width: 4),
                        Column(children: [
                          Checkbox(
                            value: r.absent,
                            onChanged: s.isLocked
                                ? null
                                : (v) {
                                    r.absent = v ?? false;
                                    if (!r.absent) r.marks = double.tryParse(_controllers[r.studentId]!.text.trim());
                                    _changed();
                                  },
                          ),
                          Text('Absent', style: theme.textTheme.labelSmall),
                        ]),
                      ]),
                    );
                  },
                ),
        ),
        _saveBar(s.isLocked, 'Save marks'),
      ],
    ]);
  }

  Widget _saveBar(bool locked, String label) => SafeArea(
        top: false,
        child: Padding(
          padding: const EdgeInsets.fromLTRB(16, 4, 16, 12),
          child: SizedBox(
            width: double.infinity,
            child: FilledButton.icon(
              onPressed: _saving || !_dirty || locked ? null : _save,
              icon: _saving
                  ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
                  : const Icon(Icons.save_outlined),
              label: Text(_dirty ? label : (_onAttendance || _onAreas ? 'No changes to save' : 'Saved')),
            ),
          ),
        ),
      );

  /// One area at a time: a letter per child, tapped again to take it off.
  List<Widget> _areaGrades(ThemeData theme, AreaSheet d) {
    final grey = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    if (d.areas.isEmpty) {
      return const [Expanded(child: _Empty(icon: Icons.palette_outlined, title: 'No co-curricular areas', text: ''))];
    }
    final area = d.areas[_area];
    return [
      Padding(
        padding: const EdgeInsets.fromLTRB(16, 0, 16, 6),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          DropdownButtonFormField<int>(
            value: _area,
            isExpanded: true,
            decoration: const InputDecoration(labelText: 'Area', isDense: true, border: OutlineInputBorder()),
            items: [for (var i = 0; i < d.areas.length; i++) DropdownMenuItem(value: i, child: Text(d.areas[i].name, overflow: TextOverflow.ellipsis))],
            onChanged: (v) => setState(() => _area = v ?? 0),
          ),
          const SizedBox(height: 8),
          Row(children: [
            Expanded(
              child: Text('Prints on the progress card · ${d.rows.where((r) => r.grades[area.id] != null).length} of ${d.rows.length} graded',
                  style: grey),
            ),
            if (d.isLocked) const Pill('Closed — results are final', tone: PillTone.warn),
          ]),
        ]),
      ),
      Expanded(
        child: d.rows.isEmpty
            ? const _Empty(icon: Icons.groups_outlined, title: 'No children in this class', text: '')
            : ListView.separated(
                padding: const EdgeInsets.fromLTRB(16, 0, 16, 96),
                itemCount: d.rows.length,
                separatorBuilder: (_, __) => const Divider(height: 1),
                itemBuilder: (context, i) {
                  final r = d.rows[i];
                  final now = r.grades[area.id];
                  // A grade saved before the school changed its letters stays visible
                  final letters = [...d.scale, if (now != null && !d.scale.contains(now)) now];
                  return Padding(
                    padding: const EdgeInsets.symmetric(vertical: 8),
                    child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      Row(children: [
                        SchoolAvatar(kind: 'students', id: r.studentId, version: r.photoUpdatedAt, name: r.name, gender: r.gender, radius: 14),
                        const SizedBox(width: 10),
                        Expanded(child: Text(r.roll == null ? r.name : '${r.roll}. ${r.name}', style: const TextStyle(fontWeight: FontWeight.w600))),
                      ]),
                      const SizedBox(height: 4),
                      Wrap(spacing: 6, children: [
                        for (final g in letters)
                          ChoiceChip(
                            label: Text(g),
                            showCheckmark: false,
                            selected: now == g,
                            onSelected: d.isLocked || _saving
                                ? null
                                : (on) {
                                    on ? r.grades[area.id] = g : r.grades.remove(area.id);
                                    _changed();
                                  },
                          ),
                      ]),
                    ]),
                  );
                },
              ),
      ),
      _saveBar(d.isLocked, 'Save grades'),
    ];
  }

  /// Days present / working days of each child, with the working days filled for the whole class at once.
  List<Widget> _attendance(ThemeData theme, AttendanceSheet d) {
    final grey = theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant);
    return [
      Padding(
        padding: const EdgeInsets.fromLTRB(16, 0, 16, 6),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Expanded(
              child: Text('Prints on the progress card · ${d.rows.where((r) => r.entered).length} of ${d.rows.length} entered',
                  style: grey),
            ),
            if (d.isLocked) const Pill('Locked — results are final', tone: PillTone.warn),
          ]),
          if (!d.isLocked && d.rows.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 8),
              child: Row(children: [
                Expanded(child: _dayBox(_classDays, label: 'Working days', onSubmitted: (_) => _fillWorkingDays())),
                const SizedBox(width: 8),
                OutlinedButton(onPressed: _saving ? null : _fillWorkingDays, child: const Text('Fill for all')),
              ]),
            ),
        ]),
      ),
      Expanded(
        child: d.rows.isEmpty
            ? const _Empty(icon: Icons.groups_outlined, title: 'No children in this class', text: '')
            : ListView.separated(
                padding: const EdgeInsets.fromLTRB(12, 0, 12, 96),
                itemCount: d.rows.length,
                separatorBuilder: (_, __) => const Divider(height: 1),
                itemBuilder: (context, i) {
                  final r = d.rows[i];
                  final problem = r.problem;
                  final last = i == d.rows.length - 1;
                  return Padding(
                    padding: const EdgeInsets.symmetric(vertical: 6),
                    child: Row(children: [
                      SizedBox(width: 28, child: Text(r.roll?.toString() ?? '—', style: theme.textTheme.bodySmall)),
                      Padding(
                        padding: const EdgeInsets.only(right: 10),
                        child: SchoolAvatar(kind: 'students', id: r.studentId, version: r.photoUpdatedAt, name: r.name, gender: r.gender, radius: 16),
                      ),
                      Expanded(
                        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                          Text(r.name, style: const TextStyle(fontWeight: FontWeight.w600)),
                          if (problem != null)
                            Text(problem, style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.error))
                          else if (r.present == null && r.working == null && r.registerWorking > 0)
                            Text('Register: ${r.registerPresent} / ${r.registerWorking}', style: grey)
                          else if (r.admissionNo != null)
                            Text('#${r.admissionNo}', style: grey),
                        ]),
                      ),
                      const SizedBox(width: 8),
                      SizedBox(
                        width: 68,
                        child: _dayBox(_present[r.studentId]!,
                            label: 'Present',
                            focus: _focus[r.studentId],
                            enabled: !d.isLocked && !_saving,
                            action: last ? TextInputAction.done : TextInputAction.next,
                            onSubmitted: (_) {
                              if (!last) _focus[d.rows[i + 1].studentId]?.requestFocus();
                            },
                            onChanged: (t) {
                              r.present = int.tryParse(t);
                              _changed();
                            }),
                      ),
                      const Padding(padding: EdgeInsets.symmetric(horizontal: 4), child: Text('/')),
                      SizedBox(
                        width: 68,
                        child: _dayBox(_working[r.studentId]!,
                            label: 'Working',
                            enabled: !d.isLocked && !_saving,
                            onChanged: (t) {
                              r.working = int.tryParse(t);
                              _changed();
                            }),
                      ),
                    ]),
                  );
                },
              ),
      ),
      _saveBar(d.isLocked, 'Save attendance'),
    ];
  }

  Widget _dayBox(TextEditingController controller, {required String label, FocusNode? focus, bool enabled = true,
          TextInputAction action = TextInputAction.done, ValueChanged<String>? onChanged, ValueChanged<String>? onSubmitted}) =>
      TextField(
        controller: controller,
        focusNode: focus,
        enabled: enabled,
        keyboardType: TextInputType.number,
        inputFormatters: [FilteringTextInputFormatter.digitsOnly, LengthLimitingTextInputFormatter(3)],
        textInputAction: action,
        onChanged: onChanged,
        onSubmitted: onSubmitted,
        decoration: InputDecoration(
          labelText: label,
          labelStyle: const TextStyle(fontSize: 12),
          isDense: true,
          border: const OutlineInputBorder(),
          contentPadding: const EdgeInsets.symmetric(horizontal: 8, vertical: 12),
        ),
      );
}

// ── Results ───────────────────────────────────────────────────────────────

class _Results extends ConsumerStatefulWidget {
  const _Results({super.key, required this.exam, required this.classId, required this.className});
  final ExamInfo exam;
  final int classId;
  final String className;

  @override
  ConsumerState<_Results> createState() => _ResultsState();
}

/// Not kept alive: coming back to the tab reloads the results after marks were saved.
class _ResultsState extends ConsumerState<_Results> {
  ExamResults? _data;
  Object? _error;
  final _remarks = <int, TextEditingController>{};
  bool _remarksDirty = false;
  bool _saving = false;
  String? _busy;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    for (final c in _remarks.values) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _load() async {
    setState(() { _error = null; _data = null; });
    try {
      final d = await ref.read(examsRepositoryProvider).results(widget.exam.id, widget.classId);
      for (final c in _remarks.values) {
        c.dispose();
      }
      _remarks
        ..clear()
        ..addAll({for (final r in d.results) r.studentId: TextEditingController(text: r.remark ?? '')});
      if (mounted) setState(() { _data = d; _remarksDirty = false; });
    } catch (e) {
      if (mounted) setState(() => _error = e);
    }
  }

  Future<void> _saveRemarks() async {
    setState(() => _saving = true);
    final ok = await attempt(
      context,
      () => ref.read(examsRepositoryProvider).saveRemarks(
          widget.exam.id, widget.classId, {for (final e in _remarks.entries) e.key: e.value.text.trim()}),
      done: 'Remarks saved',
    );
    if (mounted) setState(() { _saving = false; if (ok) _remarksDirty = false; });
  }

  Future<void> _pdf(String key, Future<Uint8List> Function() download, String fileName) async {
    setState(() => _busy = key);
    await openBytes(context, download, '${fileName.replaceAll(RegExp(r'[^A-Za-z0-9]+'), '-')}.pdf');
    if (mounted) setState(() => _busy = null);
  }

  Future<void> _publish() async {
    if (_remarksDirty) {
      toast(context, 'Save the remarks first: they are printed on the progress cards.', error: true);
      return;
    }
    final d = _data!;
    final missing = d.results.where((r) => !r.complete).length;
    var notify = true;
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, set) => AlertDialog(
          title: Text('Publish ${widget.exam.name} results of ${widget.className}?'),
          content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('Parents can then see the results and progress cards. Marks and remarks are closed while published.'
                '${missing == 0 ? '' : '\n\n$missing with missing marks will show as "not ready".'}'),
            CheckboxListTile(
              contentPadding: EdgeInsets.zero,
              controlAffinity: ListTileControlAffinity.leading,
              title: const Text('Tell parents in the app'),
              value: notify,
              onChanged: (v) => set(() => notify = v ?? true),
            ),
          ]),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
            FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Publish')),
          ],
        ),
      ),
    );
    if (ok != true || !mounted) return;
    await _setPublished(() => ref.read(examsRepositoryProvider).publish(widget.exam.id, widget.classId, notify: notify), 'Published to parents');
  }

  Future<void> _unpublish() async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Unpublish results?'),
        content: const Text('Parents will no longer see these results. Marks can be changed again.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Unpublish')),
        ],
      ),
    );
    if (ok != true || !mounted) return;
    await _setPublished(() => ref.read(examsRepositoryProvider).unpublish(widget.exam.id, widget.classId), 'Hidden from parents');
  }

  Future<void> _setPublished(Future<void> Function() action, String done) async {
    setState(() => _saving = true);
    final ok = await attempt(context, action, done: done);
    if (!mounted) return;
    setState(() => _saving = false);
    if (ok) await _load();
  }

  Future<void> _childPdfs(StudentResult r) async {
    final repo = ref.read(examsRepositoryProvider);
    final pick = await showModalBottomSheet<String>(
      context: context,
      showDragHandle: true,
      builder: (ctx) => SafeArea(
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          ListTile(title: Text(r.fullName, style: const TextStyle(fontWeight: FontWeight.w700))),
          ListTile(leading: const Icon(Icons.assignment_ind_outlined), title: Text('${widget.exam.name} progress card'),
              onTap: () => Navigator.pop(ctx, 'card')),
          ListTile(leading: const Icon(Icons.calendar_month_outlined), title: const Text("The year's progress card"),
              onTap: () => Navigator.pop(ctx, 'annual')),
          ListTile(leading: const Icon(Icons.confirmation_number_outlined), title: Text('${widget.exam.name} hall ticket'),
              onTap: () => Navigator.pop(ctx, 'hall')),
        ]),
      ),
    );
    if (!mounted || pick == null) return;
    final who = r.fullName;
    switch (pick) {
      case 'card':
        await _pdf('child', () => repo.progressCards(widget.exam.id, widget.classId, studentId: r.studentId), 'Progress-Card-${widget.exam.name}-$who');
      case 'annual':
        await _pdf('child', () => repo.annualCards(widget.classId, studentId: r.studentId), 'Annual-Progress-Card-$who');
      case 'hall':
        await _pdf('child', () => repo.hallTickets(widget.exam.id, widget.classId, studentId: r.studentId), 'Hall-Ticket-${widget.exam.name}-$who');
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    if (_error != null) return ErrorView(error: _error!, onRetry: _load);
    final d = _data;
    if (d == null) return const Center(child: CircularProgressIndicator());
    final repo = ref.read(examsRepositoryProvider);
    final done = d.results.where((r) => r.complete && r.percent != null).toList();
    final average = done.isEmpty ? null : done.fold<double>(0, (t, r) => t + r.percent!) / done.length;
    final topper = done.isEmpty ? null : done.reduce((a, b) => b.percent! > a.percent! ? b : a);
    final low = d.grades.length >= 2 ? d.grades.sublist(d.grades.length - 2).map((g) => g.grade).toList() : <String>[];
    final needHelp = done.where((r) => r.grade != null && low.contains(r.grade)).length;
    final cls = widget.className;
    final exam = widget.exam;

    return RefreshIndicator(
      onRefresh: _load,
      child: ListView(
        padding: const EdgeInsets.fromLTRB(12, 12, 12, 32),
        children: [
          GridView.count(
            crossAxisCount: 2,
            shrinkWrap: true,
            physics: const NeverScrollableScrollPhysics(),
            mainAxisSpacing: 8,
            crossAxisSpacing: 8,
            childAspectRatio: 2.1,
            children: [
              _Tile(Icons.trending_up, const Color(0xFF7C3AED), 'Class average',
                  average == null ? '—' : '${average.toStringAsFixed(1)}%',
                  average == null ? 'no complete results yet' : 'grade ${d.gradeOf(average) ?? '—'}'),
              _Tile(Icons.emoji_events_outlined, const Color(0xFF16A34A), 'Class topper', topper?.fullName ?? '—',
                  topper == null ? '' : '${marksText(topper.percent)}% · ${topper.grade ?? ''}'),
              _Tile(Icons.done_all, const Color(0xFF2563EB), 'Results complete', '${done.length} of ${d.results.length}',
                  'every subject entered'),
              _Tile(Icons.support_outlined, const Color(0xFFDC2626), 'Need extra help',
                  '$needHelp ${needHelp == 1 ? 'child' : 'children'}', low.isEmpty ? '' : 'grade ${low.join(' or ')}'),
            ],
          ),
          const SizedBox(height: 12),
          Card(
            margin: EdgeInsets.zero,
            child: ListTile(
              leading: Icon(d.publishedAt == null ? Icons.visibility_off_outlined : Icons.visibility_outlined,
                  color: d.publishedAt == null ? theme.colorScheme.onSurfaceVariant : const Color(0xFF16A34A)),
              title: Text(d.publishedAt == null ? 'Not published' : 'Published to parents',
                  style: const TextStyle(fontWeight: FontWeight.w600)),
              subtitle: Text(d.publishedAt == null
                  ? "Parents can't see these results yet.${d.canPublish ? '' : ' The office publishes them.'}"
                  : '${Fmt.date(d.publishedAt!.add(Duration(minutes: Fmt.utcOffsetMinutes)))} by ${d.publishedBy ?? 'the office'}. Marks and remarks are closed.'),
              trailing: !d.canPublish
                  ? null
                  : d.publishedAt == null
                      ? FilledButton(onPressed: _saving || done.isEmpty ? null : _publish, child: const Text('Publish'))
                      : TextButton(onPressed: _saving ? null : _unpublish, child: const Text('Unpublish')),
            ),
          ),
          const SizedBox(height: 12),
          Wrap(spacing: 8, runSpacing: 8, children: [
            _PdfButton('Progress cards', Icons.assignment_ind_outlined, _busy == 'cards',
                _busy != null ? null : () => _pdf('cards', () => repo.progressCards(exam.id, widget.classId), 'Progress-Cards-${exam.name}-$cls')),
            _PdfButton("Year's progress cards", Icons.calendar_month_outlined, _busy == 'annual',
                _busy != null ? null : () => _pdf('annual', () => repo.annualCards(widget.classId), 'Annual-Progress-Cards-$cls')),
            _PdfButton('Date sheet', Icons.event_note_outlined, _busy == 'sheet',
                _busy != null ? null : () => _pdf('sheet', () => repo.dateSheet(exam.id, widget.classId), 'Date-Sheet-${exam.name}-$cls')),
            _PdfButton('Hall tickets', Icons.confirmation_number_outlined, _busy == 'halls',
                _busy != null ? null : () => _pdf('halls', () => repo.hallTickets(exam.id, widget.classId), 'Hall-Tickets-${exam.name}-$cls')),
          ]),
          const SizedBox(height: 12),
          if (d.results.isEmpty)
            const _Empty(icon: Icons.groups_outlined, title: 'No children in this class', text: '')
          else
            for (final r in d.results)
              Card(
                margin: const EdgeInsets.only(bottom: 8),
                clipBehavior: Clip.antiAlias,
                child: ExpansionTile(
                  shape: const Border(),
                  // The child's picture with their rank in a small badge
                  leading: Stack(clipBehavior: Clip.none, children: [
                    SchoolAvatar(kind: 'students', id: r.studentId, version: r.photoUpdatedAt, name: r.fullName, gender: r.gender, radius: 20),
                    Positioned(
                      right: -4,
                      bottom: -4,
                      child: Container(
                        padding: const EdgeInsets.symmetric(horizontal: 5, vertical: 1),
                        decoration: BoxDecoration(
                          color: theme.colorScheme.primary,
                          borderRadius: BorderRadius.circular(10),
                          border: Border.all(color: theme.colorScheme.surface, width: 1.5),
                        ),
                        child: Text(r.rank?.toString() ?? '–',
                            style: TextStyle(fontSize: 10, fontWeight: FontWeight.w700, color: theme.colorScheme.onPrimary)),
                      ),
                    ),
                  ]),
                  title: Text(r.fullName + (r.rollNo == null ? '' : '  (${r.rollNo})'),
                      style: const TextStyle(fontWeight: FontWeight.w600)),
                  subtitle: Text(r.complete
                      ? '${marksText(r.total)}/${marksText(r.maxTotal)} · ${marksText(r.percent)}%${r.gpa == null ? '' : ' · GPA ${marksText(r.gpa)}'}'
                      : 'Not complete · ${r.subjects.where((s) => s.marks != null || s.absent).length} of ${r.subjects.length} subjects'),
                  trailing: r.grade == null ? null : Pill(r.grade!, tone: _gradeTone(d, r.grade!)),
                  childrenPadding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                  expandedCrossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    for (final s in r.subjects)
                      Padding(
                        padding: const EdgeInsets.symmetric(vertical: 3),
                        child: Row(children: [
                          Expanded(child: Text(s.subject)),
                          if (s.absent)
                            const Pill('AB', tone: PillTone.warn)
                          else if (s.marks == null)
                            Text('—', style: TextStyle(color: theme.colorScheme.onSurfaceVariant))
                          else ...[
                            Text(marksText(s.marks)),
                            if (s.grade != null) ...[const SizedBox(width: 8), Pill(s.grade!, tone: _gradeTone(d, s.grade!))],
                          ],
                        ]),
                      ),
                    if (r.areas.isNotEmpty)
                      Padding(
                        padding: const EdgeInsets.only(top: 6),
                        child: Wrap(spacing: 8, runSpacing: 6,
                            children: [for (final a in r.areas) Pill('${a.area}  ${a.grade}', tone: PillTone.neutral)]),
                      ),
                    const SizedBox(height: 8),
                    TextField(
                      controller: _remarks[r.studentId],
                      enabled: d.publishedAt == null,
                      maxLength: 300,
                      maxLines: 2,
                      minLines: 1,
                      decoration: const InputDecoration(
                          labelText: 'Remark for the progress card', isDense: true, border: OutlineInputBorder()),
                      onChanged: (_) {
                        if (!_remarksDirty) setState(() => _remarksDirty = true);
                      },
                    ),
                    Align(
                      alignment: Alignment.centerRight,
                      child: TextButton.icon(
                        onPressed: _busy != null ? null : () => _childPdfs(r),
                        icon: const Icon(Icons.picture_as_pdf_outlined),
                        label: const Text('Card / hall ticket'),
                      ),
                    ),
                  ],
                ),
              ),
          if (d.grades.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 4),
              child: Text('Grades: ${d.grades.map((g) => '${g.grade} ${marksText(g.minPercent)}%+').join(' · ')}',
                  style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
            ),
          if (d.results.isNotEmpty) ...[
            const SizedBox(height: 12),
            FilledButton.icon(
              onPressed: _saving || !_remarksDirty || d.publishedAt != null ? null : _saveRemarks,
              icon: const Icon(Icons.save_outlined),
              label: const Text('Save remarks'),
            ),
          ],
        ],
      ),
    );
  }

  PillTone _gradeTone(ExamResults d, String grade) {
    final i = d.grades.indexWhere((g) => g.grade == grade);
    if (i < 0) return PillTone.neutral;
    if (i <= 1) return PillTone.good;
    if (i >= d.grades.length - 2) return PillTone.bad;
    return PillTone.info;
  }
}

class _Tile extends StatelessWidget {
  const _Tile(this.icon, this.color, this.label, this.value, this.sub);
  final IconData icon;
  final Color color;
  final String label;
  final String value;
  final String sub;

  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context).textTheme;
    return Card(
      margin: EdgeInsets.zero,
      child: Padding(
        padding: const EdgeInsets.all(10),
        child: Row(children: [
          Container(
            padding: const EdgeInsets.all(7),
            decoration: BoxDecoration(color: color.withValues(alpha: 0.12), borderRadius: BorderRadius.circular(10)),
            child: Icon(icon, color: color, size: 20),
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(label, style: t.labelSmall, maxLines: 1, overflow: TextOverflow.ellipsis),
              Text(value, style: t.titleSmall?.copyWith(fontWeight: FontWeight.w700), maxLines: 1, overflow: TextOverflow.ellipsis),
              if (sub.isNotEmpty) Text(sub, style: t.labelSmall?.copyWith(color: Colors.grey.shade600), maxLines: 1, overflow: TextOverflow.ellipsis),
            ]),
          ),
        ]),
      ),
    );
  }
}

class _PdfButton extends StatelessWidget {
  const _PdfButton(this.label, this.icon, this.busy, this.onPressed);
  final String label;
  final IconData icon;
  final bool busy;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) => OutlinedButton.icon(
        onPressed: onPressed,
        icon: busy ? const SizedBox(width: 16, height: 16, child: CircularProgressIndicator(strokeWidth: 2)) : Icon(icon, size: 18),
        label: Text(label),
      );
}

class _Empty extends StatelessWidget {
  const _Empty({required this.icon, required this.title, required this.text});
  final IconData icon;
  final String title;
  final String text;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Center(
      child: Padding(
        padding: const EdgeInsets.all(32),
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          Icon(icon, size: 48, color: theme.colorScheme.outline),
          const SizedBox(height: 12),
          Text(title, style: theme.textTheme.titleMedium, textAlign: TextAlign.center),
          if (text.isNotEmpty) ...[
            const SizedBox(height: 6),
            Text(text, textAlign: TextAlign.center, style: TextStyle(color: theme.colorScheme.onSurfaceVariant)),
          ],
        ]),
      ),
    );
  }
}
