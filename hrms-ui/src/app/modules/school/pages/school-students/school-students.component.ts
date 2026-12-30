import { Component, Input, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, Location } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { SchoolService, SchoolClass, Student, StudentSave, ParentRecord, AdmissionDetails, SESSION_TYPES, ageText, sameStandard } from '../../../../core/services/school.service';
import { TransportService } from '../../../../core/services/transport.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { formatPhone, splitPhone, phoneProblem } from '../../../../shared/phone';
import { SchoolAvatarComponent } from '../../../../shared/components/school-avatar/school-avatar.component';
import { PhotoPickerComponent } from '../../../../shared/components/school-avatar/photo-picker.component';
import { AdmissionFieldsComponent } from '../../components/admission-fields/admission-fields.component';
import { AdmissionOptions, AdmissionService, emptyAdmission } from '../../../../core/services/admission.service';
import { FeePlan, FeeStructureService } from '../../../../core/services/fee-structure.service';
import { SetFeesDialogComponent } from '../../components/set-fees-dialog/set-fees-dialog.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { admissionProblemField } from '../../../../shared/india-ids';
import { country } from '../../../../core/country';
import { dobProblem, focusField } from '../../../../core/services/school-day.service';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
/**
 * School → Children. Admins add and edit children; a class teacher sees their own classes
 * here ("My Class", read-only) with the parents' contact details.
 */
@Component({
  selector: 'app-school-students',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, RouterModule, ConfirmModalComponent, PhoneInputComponent, SchoolAvatarComponent, PhotoPickerComponent, AdmissionFieldsComponent, SetFeesDialogComponent, MoneyPipe],
  templateUrl: './school-students.component.html',
  styleUrls: ['../../school-shared.scss'],
  styles: [`.fee-line { display: flex; justify-content: space-between; gap: 12px; flex-wrap: wrap; padding: 8px 12px; margin-bottom: 6px; border: 1px solid #e5e7eb; border-radius: 10px; font-size: 14px; }`]
})
export class SchoolStudentsComponent implements OnInit {
  /** Shown as a tab inside School → Registrations (no page title). */
  @Input() embedded = false;

  private school = inject(SchoolService);
  private admissionApi = inject(AdmissionService);
  private transport = inject(TransportService);
  /** India: the bus of each child who takes one. */
  buses = new Map<number, string>();
  private feeApi = inject(FeeStructureService);
  private toast = inject(ToastService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private location = inject(Location);
  private cdr = inject(ChangeDetectorRef);

  /** India: the admission form (no half day / daycare sessions; roll numbers; admission details). */
  readonly isIndia = country().code === 'IN';
  admissionOptions: AdmissionOptions | null = null;
  /** The open child's admission details (India); null while loading = sent as "unchanged". */
  admission: AdmissionDetails | null = null;

  readonly sessionTypes = SESSION_TYPES;
  readonly age = ageText;
  readonly phone = formatPhone;

  isAdmin = false;
  classes: SchoolClass[] = [];
  students: Student[] = [];
  classId: number | null = null;
  includeInactive = false;
  search = '';
  loading = true;

  showModal = false;
  editing: Student | null = null;
  /** The form was opened from the student's own page (Students → a student → Edit). */
  private returnToProfile = false;

  /** Close the child form; opened from a student's page → back to that page. */
  closeForm(): void {
    this.showModal = false;
    if (this.returnToProfile) { this.returnToProfile = false; this.location.back(); }
  }
  saving = false;
  modalError = '';
  /** "Already on the list" question from the API, answered with saveAnyway(). */
  duplicateQuestion = '';
  form: StudentSave = this.blank();

  confirmDelete: Student | null = null;

  /** All parents (admin), to link from the child form. */
  parents: ParentRecord[] = [];

  // One mother, one father (required unless "No … on record" is ticked), any guardians
  motherId: number | null = null;
  fatherId: number | null = null;
  noMother = false;
  noFather = false;
  guardianIds: number[] = [];
  parentErrors: Record<string, string> = {};

  /** The Mother and Father boxes (same markup for both). */
  readonly sides = [
    { rel: 'Mother', id: () => this.motherId, set: (v: number | null) => { this.motherId = v; this.parentErrors = {}; },
      none: () => this.noMother, setNone: (v: boolean) => { this.noMother = v; if (v) this.motherId = null; this.parentErrors = {}; } },
    { rel: 'Father', id: () => this.fatherId, set: (v: number | null) => { this.fatherId = v; this.parentErrors = {}; },
      none: () => this.noFather, setNone: (v: boolean) => { this.noFather = v; if (v) this.fatherId = null; this.parentErrors = {}; } }
  ];

  parentsFor(relationship: string, selected: number | null): ParentRecord[] {
    return this.parents.filter(p => p.relationship === relationship && (p.isActive || p.id === selected))
      .sort((a, b) => a.fullName.localeCompare(b.fullName));
  }

  get guardianChoices(): ParentRecord[] {
    return this.parents.filter(p => p.relationship === 'Guardian' && (p.isActive || this.guardianIds.includes(p.id)));
  }

  toggleGuardian(id: number, on: boolean): void {
    this.guardianIds = on ? [...this.guardianIds, id] : this.guardianIds.filter(x => x !== id);
  }

  childNames(p: ParentRecord): string { return p.children.map(c => c.fullName).join(', '); }

  // ── "+ New mother / father" without leaving the child ──
  quickAdd: string | null = null;
  quickName = '';
  quickPhone: string | null = null;
  quickEmail = '';
  quickQualification = '';
  quickOccupation = '';
  quickSaving = false;

  startQuickAdd(relationship: string): void {
    this.quickAdd = relationship;
    this.quickName = '';
    this.quickPhone = null;
    this.quickEmail = '';
    this.quickQualification = '';
    this.quickOccupation = '';
  }

  saveQuickParent(relationship: string): void {
    const email = this.quickEmail.trim() || null;
    this.quickSaving = true;
    this.school.createParent({
      fullName: this.quickName.trim(), email, phone: this.quickPhone || null, relationship,
      isActive: true, studentIds: null, createLogin: !!email,
      ...(this.isIndia ? { details: { qualification: this.quickQualification.trim() || null, occupation: this.quickOccupation.trim() || null, annualIncome: null } } : {})
    }).subscribe({
      next: r => {
        this.quickSaving = false;
        this.quickAdd = null;
        this.school.getParents().subscribe(p => {
          this.parents = p;
          if (relationship === 'Mother') this.motherId = r.id; else this.fatherId = r.id;
          this.cdr.markForCheck();
        });
        if (r.message) this.toast.success('Parent Added', r.message);
      },
      error: err => {
        this.quickSaving = false;
        this.modalError = err?.error?.message ?? 'Could not add the parent.';
        this.cdr.markForCheck();
      }
    });
  }

  private setParentsFrom(s: Student | null): void {
    const ps = s?.parents ?? [];
    this.motherId = ps.find(p => p.relationship === 'Mother')?.id ?? null;
    this.fatherId = ps.find(p => p.relationship === 'Father')?.id ?? null;
    this.guardianIds = ps.filter(p => p.relationship === 'Guardian').map(p => p.id);
    this.noMother = !!s?.noMotherOnRecord;
    this.noFather = !!s?.noFatherOnRecord;
    this.parentErrors = {};
    this.quickAdd = null;
  }

  get filtered(): Student[] {
    const q = this.search.trim().toLowerCase();
    if (!q) return this.students;
    return this.students.filter(s =>
      s.fullName.toLowerCase().includes(q)
      || (s.admissionNo ?? '').toLowerCase().includes(q)
      || s.parents.some(p => p.fullName.toLowerCase().includes(q) || (p.phone ?? '').includes(q)));
  }

  ngOnInit(): void {
    const qp = this.route.snapshot.queryParamMap.get('classId');
    this.classId = qp ? +qp : null;
    // Top bar search: …/children?q=…
    this.route.queryParamMap.subscribe(q => { const term = q.get('q'); if (term != null) { this.search = term; this.cdr.markForCheck(); } });
    // Students → a student → Edit: open that child's form; closing it returns to the student's page
    const editId = Number(this.route.snapshot.queryParamMap.get('edit'));
    this.returnToProfile = this.route.snapshot.queryParamMap.get('from') === 'profile';
    if (editId) {
      this.school.getStudent(editId).subscribe({
        next: s => { this.openEdit(s); this.cdr.markForCheck(); },
        error: err => this.toast.error('Edit', err?.error?.message ?? 'Could not open the child.')
      });
    }
    // The list, the classes and "who am I" load together (the server already limits a teacher to their
    // classes); the parents list and the admission choices are only for the forms, so they come after.
    this.load();
    this.school.getClasses().subscribe({
      next: c => {
        this.classes = c;
        this.pickTeachersClass();
        this.cdr.markForCheck();
      },
      error: err => { this.toast.error('Load Failed', err?.error?.message ?? 'Could not load classes.'); this.cdr.markForCheck(); }
    });
    if (this.isIndia) this.loadBuses();
    this.school.loadMe().subscribe(me => {
      this.isAdmin = !!me?.isAdmin;
      this.meLoaded = true;
      this.pickTeachersClass();
      if (this.isAdmin) this.loadParents();
      if (this.isAdmin && this.isIndia)
        this.admissionApi.options().subscribe({ next: o => { this.admissionOptions = o; this.cdr.markForCheck(); }, error: () => {} });
      this.cdr.markForCheck();
    });
  }

  private loadBuses(): void {
    this.transport.classBuses().subscribe({
      next: list => {
        this.buses = new Map(list.map(b => [b.studentId, b.morning === b.evening ? b.morning! : [b.morning && `Morning: ${b.morning}`, b.evening && `Evening: ${b.evening}`].filter(Boolean).join('; ')]));
        this.cdr.markForCheck();
      },
      error: () => {}
    });
  }

  private meLoaded = false;

  /** A teacher with a single class sees it named in the class box (the list is already theirs). */
  private pickTeachersClass(): void {
    if (this.meLoaded && !this.isAdmin && !this.classId && this.classes.length === 1) this.classId = this.classes[0].id;
  }

  load(): void {
    this.loading = true;
    this.school.getStudents(this.classId, this.includeInactive).subscribe({
      next: s => { this.students = s; this.loading = false; this.cdr.markForCheck(); },
      error: err => {
        this.loading = false;
        this.toast.error('Load Failed', err?.error?.message ?? 'Could not load children.');
        this.cdr.markForCheck();
      }
    });
  }

  loadParents(): void {
    this.school.getParents().subscribe({ next: p => { this.parents = p; this.cdr.markForCheck(); }, error: () => {} });
  }

  onClassChange(): void {
    // Address bar only: a router navigation would rebuild the page (NoReuseStrategy)
    this.location.replaceState(this.router.url.split('?')[0], this.classId ? `classId=${this.classId}` : '');
    this.load();
  }

  blank(): StudentSave {
    return {
      fullName: '', admissionNo: null, dateOfBirth: null, gender: null, classId: this.classId ?? null,
      sessionType: 'Full day', joinedOn: null, medicalNotes: null, emergencyContactName: null,
      emergencyContactPhone: null, notes: null, isActive: true, parentIds: [],
      // India: "admission confirmed" on WhatsApp to the parents (the office can untick it)
      notifyParents: true
    };
  }

  openCreate(): void {
    this.editing = null;
    this.form = this.blank();
    this.setParentsFrom(null);
    this.admission = this.isIndia ? emptyAdmission() : null;
    this.modalError = '';
    this.duplicateQuestion = '';
    this.showModal = true;
    this.refreshAdmissionNo();
  }

  /** A TC was issued from the open child: the child is now inactive, so close the form (saving it would undo that). */
  tcIssued(): void {
    this.showModal = false;
    this.editing = null;
    this.toast.success('Transfer Certificate', 'TC issued. Children marked as left are listed under "Show inactive".');
    this.load();
  }

  /** India: admission numbers are given automatically (School → Admission → Settings). */
  /** Date of birth problem shown under the box (India: at least 3 years old). */
  get dobError(): string { return dobProblem(this.form.dateOfBirth, this.isIndia); }

  get autoAdmissionNo(): boolean { return this.isIndia && !!this.admissionOptions?.settings.auto; }

  /** The number a new child will get (preview; the server gives it on save). */
  nextAdmissionNo: string | null = null;
  refreshAdmissionNo(): void {
    if (!this.autoAdmissionNo || this.editing) return;
    this.admissionApi.nextNumber(this.form.classId).subscribe({
      next: r => { this.nextAdmissionNo = r.number; this.cdr.markForCheck(); }, error: () => {}
    });
  }

  openEdit(s: Student): void {
    this.editing = s;
    this.form = {
      fullName: s.fullName, admissionNo: s.admissionNo, dateOfBirth: s.dateOfBirth?.substring(0, 10) ?? null,
      gender: s.gender, classId: s.classId, sessionType: s.sessionType, joinedOn: s.joinedOn?.substring(0, 10) ?? null,
      medicalNotes: s.medicalNotes, emergencyContactName: s.emergencyContactName,
      emergencyContactPhone: s.emergencyContactPhone, notes: s.notes, isActive: s.isActive,
      parentIds: s.parents.map(p => p.id)
    };
    this.setParentsFrom(s);
    this.admission = null;
    this.setFees = false;
    this.correctClass = false;
    this.classChangeReason = '';
    if (this.isIndia && this.isAdmin) this.loadPlans(s.id);
    if (this.isIndia && this.isAdmin)
      this.admissionApi.details(s.id).subscribe({
        next: d => { if (this.editing?.id === s.id) { this.admission = { ...d, aadhaar: null }; this.cdr.markForCheck(); } },
        error: err => { this.modalError = err?.error?.message ?? 'Could not load the admission details.'; this.cdr.markForCheck(); }
      });
    this.modalError = '';
    this.duplicateQuestion = '';
    this.showModal = true;
  }

  // ── India: the child's yearly fees ──
  /** The open child's fees, newest year first; null while loading. */
  plans: FeePlan[] | null = null;
  setFees = false;

  private loadPlans(id: number): void {
    this.plans = null;
    this.feeApi.plans(id).subscribe({
      next: p => { if (this.editing?.id === id) { this.plans = p; this.cdr.markForCheck(); } },
      error: () => { if (this.editing?.id === id) { this.plans = []; this.cdr.markForCheck(); } }
    });
  }

  feesClosed(saved: boolean): void {
    this.setFees = false;
    if (saved && this.editing) this.loadPlans(this.editing.id);
  }

  /** New photo saved from the edit form: show it in the list straight away. */
  photoChanged(id: number, version: string | null): void {
    const s = this.students.find(x => x.id === id);
    if (s) s.photoUpdatedAt = version;
    if (this.editing?.id === id) this.editing.photoUpdatedAt = version;
    this.cdr.markForCheck();
  }

  // ── India: during the year only the section changes; a wrong class is corrected with a reason ──
  correctClass = false;
  classChangeReason = '';

  get sectionsOnly(): boolean { return this.isIndia && !!this.editing?.classId && this.classes.some(c => c.id === this.editing!.classId); }

  get formClasses(): SchoolClass[] {
    if (!this.sectionsOnly || this.correctClass) return this.classes;
    const now = this.classes.find(c => c.id === this.editing!.classId)!;
    return this.classes.filter(c => sameStandard(c, now));
  }

  toggleCorrectClass(): void {
    this.correctClass = !this.correctClass;
    this.classChangeReason = '';
    if (!this.correctClass) this.form.classId = this.editing!.classId;
  }

  saveAnyway(): void { this.save(true); }

  save(allowDuplicate = false): void {
    if (!this.form.fullName.trim()) { this.modalError = "Enter the child's name."; return; }
    // Shown under the date box only (it goes away as soon as the date is right)
    if (this.dobError) { this.modalError = ''; focusField('st-dob'); return; }
    const ph = splitPhone(this.form.emergencyContactPhone);
    const problem = this.isIndia ? null : phoneProblem(ph.country, ph.national);   // India: the box isn't shown
    if (problem) { this.modalError = 'Emergency contact phone: ' + problem; return; }
    if (this.sectionsOnly && this.correctClass && this.form.classId !== this.editing!.classId && !this.classChangeReason.trim()) {
      this.modalError = 'Write why the class is corrected.'; focusField('st-class-reason'); return;
    }
    // Aadhaar, PEN, APAAR, PIN: the problem is shown under the box
    const wrong = this.isIndia && this.admission ? admissionProblemField(this.admission) : null;
    if (wrong) { this.modalError = ''; focusField(wrong); return; }
    // Both parents, unless "No mother / father on record" is ticked (single parent)
    this.parentErrors = {};
    if (!this.motherId && !this.noMother) this.parentErrors['Mother'] = 'Choose the mother, or tick "No mother on record".';
    if (!this.fatherId && !this.noFather) this.parentErrors['Father'] = 'Choose the father, or tick "No father on record".';
    if (Object.keys(this.parentErrors).length) { this.modalError = 'Please complete the parents.'; return; }
    this.modalError = '';
    this.duplicateQuestion = '';
    this.saving = true;
    const body: StudentSave = {
      ...this.form,
      fullName: this.form.fullName.trim(),
      dateOfBirth: this.form.dateOfBirth || null,
      joinedOn: this.form.joinedOn || null,
      classId: this.form.classId || null,
      parentIds: [...(this.motherId ? [this.motherId] : []), ...(this.fatherId ? [this.fatherId] : []), ...this.guardianIds],
      noMotherOnRecord: this.noMother,
      noFatherOnRecord: this.noFather,
      allowDuplicate,
      ...(this.sectionsOnly && this.correctClass && this.classChangeReason.trim() ? { classChangeReason: this.classChangeReason.trim() } : {}),
      // India: the admission form's details (not loaded yet = leave unchanged)
      ...(this.isIndia && this.admission ? { admission: { ...this.admission } } : {}),
      notifyParents: this.isIndia && !this.editing && this.form.notifyParents !== false
    };
    const req = this.editing ? this.school.updateStudent(this.editing.id, body) : this.school.createStudent(body);
    req.subscribe({
      next: (r: { admissionNo?: string | null; whatsAppQueued?: number; smsQueued?: number }) => {
        this.saving = false;
        this.closeForm();
        const givenNo = !this.editing && !body.admissionNo && r?.admissionNo ? ` Admission no. ${r.admissionNo}.` : '';
        const wa = r?.whatsAppQueued || r?.smsQueued
          ? ` "Admission confirmed" is on its way to the parents (${[r.whatsAppQueued ? 'WhatsApp' : '', r.smsQueued ? 'SMS' : ''].filter(Boolean).join(' and ')}).` : '';
        this.toast.success(this.editing ? 'Child Updated' : 'Child Added',
          (this.editing || body.parentIds?.length ? body.fullName
            : `${body.fullName} was added. You can link the parents now (Edit) or under School → Parents.`) + givenNo + wa);
        if (givenNo) this.admissionApi.options(true).subscribe(o => this.admissionOptions = o);
        this.load();
        this.loadParents();
      },
      error: err => {
        this.saving = false;
        if (err?.error?.duplicate) this.duplicateQuestion = err.error.message;
        else this.modalError = err?.error?.message ?? 'Could not save.';
        this.cdr.markForCheck();
      }
    });
  }

  remove(): void {
    const s = this.confirmDelete;
    this.confirmDelete = null;
    if (!s) return;
    this.school.deleteStudent(s.id).subscribe({
      next: () => { this.toast.success('Deleted', `${s.fullName} was removed.`); this.load(); },
      error: err => this.toast.error('Delete Failed', err?.error?.message ?? 'Could not delete.')
    });
  }

  /** Opens (or starts) the thread with this child's parents. */
  message(s: Student, kind: 'Teacher' | 'Office'): void {
    this.school.openConversation(s.id, kind).subscribe({
      next: c => this.router.navigate(['/school/messages'], { queryParams: { c: c.id } }),
      error: err => this.toast.error('Messages', err?.error?.message ?? 'Could not open the conversation.')
    });
  }

  /** Admins message as the office unless they are this class's teacher. */
  messageKind(s: Student): 'Teacher' | 'Office' {
    const me = this.school.me;
    return me && !me.isAdmin ? 'Teacher'
      : me?.classes.some(c => c.id === s.classId) ? 'Teacher' : 'Office';
  }
}
