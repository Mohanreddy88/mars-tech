import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/widgets/error_view.dart';
import '../data/exams.dart';
import 'school_avatar.dart';
import 'school_widgets.dart';

/// Marks & Results (India schools): admins and class teachers enter each subject's marks for
/// their classes, see the class results, write the remark for the progress card and open the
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
        title: const Text('Discard the marks?'),
        content: const Text("The marks you typed haven't been saved."),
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
    return DefaultTabController(
      length: 2,
      child: Scaffold(
        appBar: AppBar(
          title: const Text('Marks & Results'),
          bottom: const TabBar(tabs: [Tab(text: 'Enter marks'), Tab(text: 'Results')]),
        ),
        body: mine.when(
          loading: () => const Center(child: CircularProgressIndicator()),
          error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(myExamsProvider)),
          data: (m) {
            if (m.yearName == null || m.exams.isEmpty || m.classes.isEmpty) {
              return _Empty(
                icon: Icons.fact_check_outlined,
                title: 'No exams to enter yet',
                text: m.isAdmin
                    ? "Set up this year's subjects and exams on the website (School → Exams)."
                    : "The office hasn't set up exams for your classes yet.",
              );
            }
            final classId = m.classes.any((c) => c.id == _classId) ? _classId! : m.classes.first.id;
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
                          onDirty: (d) => _marksDirty = d,
                        ),
                        _Results(key: ValueKey('r-$classId-${exam.id}'), exam: exam, classId: classId,
                            className: m.classes.firstWhere((c) => c.id == classId).name),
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
  const _EnterMarks({super.key, required this.exam, required this.classId, required this.subjects, required this.onDirty});
  final ExamInfo exam;
  final int classId;
  final List<ClassSubject> subjects;
  final ValueChanged<bool> onDirty;

  @override
  ConsumerState<_EnterMarks> createState() => _EnterMarksState();
}

class _EnterMarksState extends ConsumerState<_EnterMarks> with AutomaticKeepAliveClientMixin {
  int? _subjectId;
  MarkSheet? _sheet;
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
    if (widget.subjects.isNotEmpty) _load(widget.subjects.first.subjectId);
  }

  @override
  void dispose() {
    for (final c in _controllers.values) {
      c.dispose();
    }
    for (final f in _focus.values) {
      f.dispose();
    }
    super.dispose();
  }

  bool get _dirty => _sheet?.rows.any((r) => r.changed) ?? false;

  void _changed() {
    widget.onDirty(_dirty);
    setState(() {});
  }

  Future<void> _load(int subjectId) async {
    setState(() { _subjectId = subjectId; _loading = true; _error = null; });
    try {
      final s = await ref.read(examsRepositoryProvider).marks(widget.exam.id, widget.classId, subjectId);
      for (final c in _controllers.values) {
        c.dispose();
      }
      _controllers.clear();
      for (final r in s.rows) {
        _controllers[r.studentId] = TextEditingController(text: marksText(r.marks));
        _focus.putIfAbsent(r.studentId, FocusNode.new);
      }
      if (!mounted) return;
      setState(() { _sheet = s; _loading = false; });
      widget.onDirty(false);
    } catch (e) {
      if (mounted) setState(() { _error = e; _loading = false; });
    }
  }

  Future<void> _pickSubject(int id) async {
    if (id == _subjectId) return;
    if (_dirty) {
      final ok = await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: const Text('Save the marks first?'),
          content: const Text("The marks you typed for this subject haven't been saved."),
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
    if (widget.subjects.isEmpty) {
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
            for (final sub in widget.subjects)
              Padding(
                padding: const EdgeInsets.only(right: 8),
                child: ChoiceChip(
                  label: Text(sub.name),
                  selected: sub.subjectId == _subjectId,
                  onSelected: (_) => _pickSubject(sub.subjectId),
                ),
              ),
          ],
        ),
      ),
      if (_loading)
        const Expanded(child: Center(child: CircularProgressIndicator()))
      else if (_error != null)
        Expanded(child: ErrorView(error: _error!, onRetry: () => _load(_subjectId!)))
      else if (s != null) ...[
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 0, 16, 6),
          child: Row(children: [
            Expanded(
              child: Text('Out of ${marksText(s.maxMarks)} · ${s.rows.where((r) => r.entered).length} of ${s.rows.length} entered',
                  style: theme.textTheme.bodySmall?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
            ),
            if (s.isLocked) const Pill('Locked — results are final', tone: PillTone.warn),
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
        SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 4, 16, 12),
            child: SizedBox(
              width: double.infinity,
              child: FilledButton.icon(
                onPressed: _saving || !_dirty || s.isLocked ? null : _save,
                icon: _saving
                    ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
                    : const Icon(Icons.save_outlined),
                label: Text(_dirty ? 'Save marks' : 'Saved'),
              ),
            ),
          ),
        ),
      ],
    ]);
  }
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
                    const SizedBox(height: 8),
                    TextField(
                      controller: _remarks[r.studentId],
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
              onPressed: _saving || !_remarksDirty ? null : _saveRemarks,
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
