import { Component, EventEmitter, OnInit, Output, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SchoolService, SchoolClass, StudentSave, ParentRecord, AdmissionDetails, SESSION_TYPES } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { splitPhone, phoneProblem } from '../../../../shared/phone';
import { country } from '../../../../core/country';
import { AdmissionService, AdmissionOptions, TcReadResult, emptyAdmission, shrinkPhoto } from '../../../../core/services/admission.service';
import { FeeQuote, FeeStructureService, StructureItem, StructureTerm, splitByPercent } from '../../../../core/services/fee-structure.service';
import { AdmissionFieldsComponent } from '../admission-fields/admission-fields.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { WhatsAppManual, WhatsAppService } from '../../../../core/services/whatsapp.service';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { dobProblem, focusField } from '../../../../core/services/school-day.service';
/** India: the fees chosen at admission (Fee Structure of the year). */
interface FeesStep {
  /** Set the fees now (off = later, under Fee Collection). */
  enabled: boolean;
  yearId: number | null;
  /** Yearly tuition; prefilled from the class, the office may type another amount. */
  tuition: number | null;
  discountMode: 'amount' | 'percent';
  discountValue: number | null;
  discountReason: string;
  transportItemId: number | null;
  /** One-time fees and the deposit ticked to bill now. */
  admissionItemIds: Set<number>;
  sendNow: boolean;
  /** Saved: the fees are already set, so a retry doesn't add them twice. */
  done: boolean;
}

type Side = 'Mother' | 'Father';
type Mode = 'existing' | 'new' | 'none';

interface ParentStep {
  mode: Mode;
  existingId: number | null;
  search: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  /** Create the parent-app login and email the "Set my password" link. */
  invite: boolean;
  /** Set once the new parent is saved, so a retry doesn't add them twice. */
  createdId: number | null;
}

/**
 * School → Registrations → "New registration": a child and their mother and father in one go.
 * Step 1 child, step 2 parents (pick an existing parent — e.g. a sibling's — or add a new one,
 * optionally with a login invite), step 3 check and save. Saving adds new parents first, then the
 * child linked to them; parents already saved are remembered, so a retry never duplicates them.
 *
 * India ("New admission"): step 1 also has the admission form's details, and a Fees step comes
 * before the check: the class's yearly tuition from the Fee Structure, a discount (tuition only),
 * transport, the one-time fees and the caution deposit, and the final amount — saved as the child's
 * fee plan (term invoices), optionally sent to the parents straight away. Saving also sends
 * "admission confirmed" on WhatsApp to the parents (ticked by default); when WhatsApp isn't connected
 * the wizard ends on a page with "Open in WhatsApp" for each parent instead.
 */
@Component({
  selector: 'app-registration-wizard',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, PhoneInputComponent, AdmissionFieldsComponent, MoneyPipe],
  templateUrl: './registration-wizard.component.html',
  styleUrls: ['../../school-shared.scss', './registration-wizard.component.scss']
})
export class RegistrationWizardComponent implements OnInit {
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  /** Closed; `saved` is true when a child was registered. */
  @Output() closed = new EventEmitter<boolean>();

  readonly sessionTypes = SESSION_TYPES;
  /** India: no half day / daycare sessions (the admission form is under Add Child). */
  readonly isIndia = country().code === 'IN';
  readonly sides: Side[] = ['Mother', 'Father'];

  step = 1;
  classes: SchoolClass[] = [];
  parents: ParentRecord[] = [];
  error = '';
  duplicateQuestion = '';
  saving = false;

  child: StudentSave = {
    fullName: '', admissionNo: null, dateOfBirth: null, gender: null, classId: null,
    sessionType: 'Full day', joinedOn: null, medicalNotes: null, emergencyContactName: null,
    emergencyContactPhone: null, notes: null, isActive: true
  };

  side: Record<Side, ParentStep> = { Mother: this.blankParent(), Father: this.blankParent() };

  // ── India: admission form and fees ──
  private admissionApi = inject(AdmissionService);
  private feeApi = inject(FeeStructureService);
  admission: AdmissionDetails | null = this.isIndia ? emptyAdmission() : null;
  admissionOptions: AdmissionOptions | null = null;
  showAdmissionForm = false;
  /** Saved child (India: kept so a failed fee step can be retried without adding the child twice). */
  childId: number | null = null;
  quote: FeeQuote | null = null;
  quoteLoading = false;
  fees: FeesStep = {
    enabled: true, yearId: null, tuition: null, discountMode: 'amount', discountValue: null, discountReason: '',
    transportItemId: null, admissionItemIds: new Set<number>(), sendNow: true, done: false
  };
  // ── India: "admission confirmed" on WhatsApp ──
  private wa = inject(WhatsAppService);
  notifyParents = true;
  /** Messages queued by the server when the child was saved. */
  private whatsAppQueued = 0;
  private smsQueued = 0;
  /** Saved, WhatsApp not sent automatically: the office sends each parent's message by hand. */
  done: { message: string; manual: WhatsAppManual[] } | null = null;

  /** Steps: India Child · Parents · Fees · Check; elsewhere Child · Parents · Check. */
  get lastStep(): number { return this.isIndia ? 4 : 3; }
  get feesStep(): number { return this.isIndia ? 3 : -1; }

  ngOnInit(): void {
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
    this.school.getParents().subscribe({ next: p => { this.parents = p.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
    if (this.isIndia)
      this.admissionApi.options().subscribe({ next: o => { this.admissionOptions = o; this.refreshAdmissionNo(); this.cdr.markForCheck(); }, error: () => {} });
  }

  /** Date of birth problem shown under the box: not in the future, and (India) at least 3 years old today. */
  get dobError(): string { return dobProblem(this.child.dateOfBirth, this.isIndia); }

  get autoAdmissionNo(): boolean { return this.isIndia && !!this.admissionOptions?.settings.auto; }

  /** India, automatic numbers: the number the child will get (the class decides the branch in a school group). */
  nextAdmissionNo: string | null = null;
  refreshAdmissionNo(): void {
    if (!this.autoAdmissionNo) return;
    this.admissionApi.nextNumber(this.child.classId).subscribe({
      next: r => { this.nextAdmissionNo = r.number; this.cdr.markForCheck(); }, error: () => {}
    });
  }

  /** The fee structure for the chosen year and class; tuition prefilled from the class. */
  loadQuote(keepTuition = false): void {
    this.quoteLoading = true;
    this.feeApi.quote(this.fees.yearId, this.child.classId).subscribe({
      next: q => {
        const first = this.quote == null;
        this.quote = q;
        this.quoteLoading = false;
        this.fees.yearId = q.yearId;
        if (!keepTuition || this.fees.tuition == null) this.fees.tuition = q.tuition;
        // At admission every one-time fee and deposit is ticked to start with
        if (first || !keepTuition) this.fees.admissionItemIds = new Set(this.admissionItems.map(i => i.id!).filter(id => id != null));
        if (this.fees.transportItemId && !this.transportItems.some(i => i.id === this.fees.transportItemId)) this.fees.transportItemId = null;
        this.cdr.markForCheck();
      },
      error: err => { this.quoteLoading = false; this.error = err?.error?.message ?? 'Could not load the fee structure.'; this.cdr.markForCheck(); }
    });
  }

  get transportItems(): StructureItem[] { return this.quote?.structure?.items.filter(i => i.kind === 'Transport') ?? []; }
  get admissionItems(): StructureItem[] { return this.quote?.structure?.items.filter(i => i.kind !== 'Transport') ?? []; }
  get tuitionTerms(): StructureTerm[] { return this.quote?.structure?.terms.filter(t => t.category === 'Tuition') ?? []; }
  get transportTerms(): StructureTerm[] { return this.quote?.structure?.terms.filter(t => t.category === 'Transport') ?? []; }

  toggleAdmissionItem(id: number, on: boolean): void { on ? this.fees.admissionItemIds.add(id) : this.fees.admissionItemIds.delete(id); }

  get tuitionAmount(): number { return Math.max(0, Number(this.fees.tuition) || 0); }
  get discountAmount(): number {
    const v = Math.max(0, Number(this.fees.discountValue) || 0);
    const d = this.fees.discountMode === 'percent' ? Math.round(this.tuitionAmount * Math.min(v, 100) / 100) : v;
    return Math.min(d, this.tuitionAmount);
  }
  get netTuition(): number { return this.tuitionAmount - this.discountAmount; }
  get transportAmount(): number { return this.transportItems.find(i => i.id === this.fees.transportItemId)?.amount ?? 0; }
  get admissionAmount(): number { return this.admissionItems.filter(i => this.fees.admissionItemIds.has(i.id!)).reduce((a, i) => a + i.amount, 0); }
  get yearTotal(): number { return this.netTuition + this.transportAmount + this.admissionAmount; }
  get tuitionShares(): number[] { return splitByPercent(this.netTuition, this.tuitionTerms.map(t => t.percent)); }
  get transportShares(): number[] { return splitByPercent(this.transportAmount, this.transportTerms.map(t => t.percent)); }
  get yearName(): string { return this.quote?.years.find(y => y.id === this.fees.yearId)?.name ?? ''; }

  private blankParent(): ParentStep {
    return { mode: 'new', existingId: null, search: '', fullName: '', email: null, phone: null, invite: true, createdId: null };
  }

  /** Existing parents with this relationship, filtered by the search box (name, phone, email, child). */
  candidates(s: Side): ParentRecord[] {
    const q = this.side[s].search.trim().toLowerCase();
    return this.parents.filter(p => p.relationship === s && (!q
      || p.fullName.toLowerCase().includes(q) || (p.phone ?? '').includes(q) || (p.email ?? '').toLowerCase().includes(q)
      || p.children.some(c => c.fullName.toLowerCase().includes(q)))).slice(0, 8);
  }

  childNames(p: ParentRecord): string { return p.children.map(c => c.fullName).join(', '); }
  parentName(id: number | null): string { return this.parents.find(p => p.id === id)?.fullName ?? ''; }
  className(id: number | null): string { return this.classes.find(c => c.id === id)?.name ?? 'No class yet'; }

  next(): void {
    this.error = '';
    if (this.step === 1) {
      if (!this.child.fullName.trim()) { this.error = "Enter the child's name."; return; }
      // Shown under the date box only (it goes away as soon as the date is right)
      if (this.dobError) { focusField('rg-dob'); return; }
      const ph = splitPhone(this.child.emergencyContactPhone);
      const problem = phoneProblem(ph.country, ph.national);
      if (problem) { this.error = 'Emergency contact phone: ' + problem; return; }
    }
    if (this.step === 2) {
      for (const s of this.sides) {
        const p = this.side[s];
        if (p.mode === 'existing' && !p.existingId) { this.error = `Choose the ${s.toLowerCase()} from the list, or add a new one.`; return; }
        if (p.mode === 'new' && p.createdId == null) {
          if (!p.fullName.trim()) { this.error = `Enter the ${s.toLowerCase()}'s name.`; return; }
          const ph = splitPhone(p.phone);
          const problem = phoneProblem(ph.country, ph.national);
          if (problem) { this.error = `${s}'s phone: ${problem}`; return; }
          if (p.invite && !p.email?.trim()) { this.error = `Add the ${s.toLowerCase()}'s email for the login invite, or untick "Send app login".`; return; }
        }
      }
      if (this.side.Mother.mode === 'none' && this.side.Father.mode === 'none') {
        this.error = 'Add at least one parent (mother or father).'; return;
      }
    }
    if (this.step === this.feesStep && this.fees.enabled && !this.fees.done) {
      if (!this.quote?.structure) { this.error = 'There is no fee structure for this year. Untick "Set the fees now" to add them later.'; return; }
      if (this.fees.tuition == null || this.fees.tuition < 0) { this.error = 'Enter the yearly tuition fee.'; return; }
      if (this.fees.discountMode === 'percent' && (Number(this.fees.discountValue) || 0) > 100) { this.error = 'The discount can be at most 100%.'; return; }
      if ((Number(this.fees.discountValue) || 0) > 0 && this.fees.discountMode === 'amount' && Number(this.fees.discountValue) > this.tuitionAmount) {
        this.error = 'The discount can\'t be more than the tuition fee.'; return;
      }
    }
    this.step++;
    // Entering the fees: (re)load the structure for the child's class
    if (this.step === this.feesStep && !this.fees.done && (this.quote == null || this.quotedClassId !== this.child.classId)) {
      const keep = this.quote != null && this.quotedClassId === this.child.classId;
      this.quotedClassId = this.child.classId;
      this.loadQuote(keep);
    }
  }

  private quotedClassId: number | null | undefined = undefined;

  back(): void { this.error = ''; this.duplicateQuestion = ''; this.step--; }

  save(allowDuplicate = false): void {
    this.error = '';
    this.duplicateQuestion = '';
    this.saving = true;
    this.saveParents(0, allowDuplicate);
  }

  /** New parents one by one (sides[i]), then the child. */
  private saveParents(i: number, allowDuplicate: boolean): void {
    if (i >= this.sides.length) { this.saveChild(allowDuplicate); return; }
    const s = this.sides[i];
    const p = this.side[s];
    if (p.mode !== 'new' || p.createdId != null) { this.saveParents(i + 1, allowDuplicate); return; }
    this.school.createParent({
      fullName: p.fullName.trim(), email: p.email?.trim() || null, phone: p.phone || null,
      relationship: s, isActive: true, studentIds: null, createLogin: p.invite && !!p.email?.trim()
    }).subscribe({
      next: r => { p.createdId = r.id; this.saveParents(i + 1, allowDuplicate); },
      error: err => this.fail(`${s}: ${err?.error?.message ?? 'could not be saved.'}`)
    });
  }

  private parentId(s: Side): number | null {
    const p = this.side[s];
    return p.mode === 'existing' ? p.existingId : p.mode === 'new' ? p.createdId : null;
  }

  private saveChild(allowDuplicate: boolean): void {
    if (this.childId != null) { this.saveFees(); return; }   // a retry after the fees failed
    const ids = this.sides.map(s => this.parentId(s)).filter((x): x is number => x != null);
    this.school.createStudent({
      ...this.child,
      admissionNo: this.autoAdmissionNo ? null : this.child.admissionNo,
      fullName: this.child.fullName.trim(),
      dateOfBirth: this.child.dateOfBirth || null,
      joinedOn: this.child.joinedOn || null,
      classId: this.child.classId || null,
      parentIds: ids,
      noMotherOnRecord: this.side.Mother.mode === 'none',
      noFatherOnRecord: this.side.Father.mode === 'none',
      allowDuplicate,
      ...(this.isIndia && this.admission ? { admission: { ...this.admission } } : {}),
      notifyParents: this.isIndia && this.notifyParents
    }).subscribe({
      next: r => {
        this.childId = r.id;
        this.whatsAppQueued = r.whatsAppQueued ?? 0;
        this.smsQueued = r.smsQueued ?? 0;
        this.saveTcDocument();
        this.givenAdmissionNo = (this.autoAdmissionNo || !this.child.admissionNo) && r.admissionNo ? r.admissionNo : null;
        if (this.isIndia && this.fees.enabled && this.quote?.structure && !this.fees.done) { this.saveFees(); return; }
        this.finish('');
      },
      error: err => {
        if (err?.error?.duplicate) { this.saving = false; this.duplicateQuestion = err.error.message; this.cdr.markForCheck(); return; }
        this.fail(err?.error?.message ?? 'The child could not be saved.');
      }
    });
  }

  private givenAdmissionNo: string | null = null;

  // ── India: fill the form from the previous school's TC ──
  tcReading = false;
  tcRead = false;
  tcFileName = '';
  /** Names of the fields filled from the TC (shown so the office checks them). */
  tcFilled: string[] = [];
  /** Old admission no. / leaving date: shown, not saved. */
  tcNote = '';
  private tcKeys = new Set<string>();
  /** Kept to save in the child's documents once the child is saved. */
  private tcFile: File | null = null;

  fromTc(key: string): boolean { return this.tcKeys.has(key); }

  async readTc(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.error = '';
    this.tcReading = true;
    this.cdr.markForCheck();
    const blob = await shrinkPhoto(file);
    if (blob.size > 5 * 1024 * 1024) {
      this.tcReading = false;
      this.error = 'The TC file is larger than 5 MB. Take the photo again at a lower resolution, or scan it as a PDF.';
      this.cdr.markForCheck();
      return;
    }
    const name = blob === file ? file.name : file.name.replace(/\.[^.]+$/, '') + '.jpg';
    this.admissionApi.readTc(blob, name).subscribe({
      next: r => {
        this.tcReading = false;
        this.tcRead = true;
        this.tcFileName = file.name;
        this.tcFile = blob === file ? file : new File([blob], name, { type: 'image/jpeg' });
        this.applyTc(r);
        this.cdr.markForCheck();
      },
      error: err => {
        this.tcReading = false;
        this.error = err?.error?.message ?? 'The TC could not be read. You can type the details instead.';
        this.cdr.markForCheck();
      }
    });
  }

  /**
   * What the TC says goes into the form — only into empty boxes, so nothing the office already typed is
   * overwritten. The parents' names go to the Parents step (new parent).
   */
  private applyTc(r: TcReadResult): void {
    this.tcKeys.clear();
    const filled: string[] = [];
    const put = (key: string, label: string, value: string | null, empty: boolean, set: () => void) => {
      if (value && empty) { set(); this.tcKeys.add(key); filled.push(label); }
    };
    put('studentName', "child's name", r.studentName, !this.child.fullName.trim(), () => this.child.fullName = r.studentName!);
    put('dateOfBirth', 'date of birth', r.dateOfBirth, !this.child.dateOfBirth, () => this.child.dateOfBirth = r.dateOfBirth);
    put('gender', 'gender', r.gender, !this.child.gender, () => this.child.gender = r.gender);
    put('motherName', "mother's name", r.motherName, this.side.Mother.mode === 'new' && this.side.Mother.createdId == null && !this.side.Mother.fullName.trim(),
      () => this.side.Mother.fullName = r.motherName!);
    put('fatherName', "father's name", r.fatherName, this.side.Father.mode === 'new' && this.side.Father.createdId == null && !this.side.Father.fullName.trim(),
      () => this.side.Father.fullName = r.fatherName!);
    const a = this.admission;
    if (a) {
      const fields: [keyof TcReadResult & keyof typeof a, string][] = [
        ['religion', 'religion'], ['category', 'category'], ['subCaste', 'caste'], ['nationality', 'nationality'],
        ['motherTongue', 'mother tongue'], ['identificationMark1', 'identification mark'], ['identificationMark2', 'second identification mark'],
        ['pen', 'PEN'], ['apaarId', 'APAAR ID'], ['previousSchool', 'previous school'], ['previousClass', 'class studied there'],
        ['previousTcNo', 'TC number'], ['previousTcDate', 'TC date']
      ];
      for (const [key, label] of fields)
        put(key, label, r[key] as string | null, !(a as unknown as Record<string, unknown>)[key],
          () => (a as unknown as Record<string, unknown>)[key] = r[key]);
      // The admission form opens, so the filled previous-school details are seen
      if (fields.some(([k]) => this.tcKeys.has(k))) this.showAdmissionForm = true;
    }
    this.tcFilled = filled;
    const notes = [r.oldAdmissionNo ? `Admission no. there: ${r.oldAdmissionNo}.` : '',
                   r.leavingDate ? `Left on ${r.leavingDate.split('-').reverse().join('-')}.` : ''].filter(Boolean);
    this.tcNote = notes.length ? ' ' + notes.join(' ') : '';
    if (!filled.length) this.tcNote = ' Everything it read was already filled in.' + this.tcNote;
  }

  /** The TC that filled the form goes into the child's documents (a failure is only a warning). */
  private saveTcDocument(): void {
    if (!this.tcFile || this.childId == null) return;
    const file = this.tcFile;
    this.tcFile = null;
    this.admissionApi.uploadDocument(this.childId, 'Transfer certificate', file).subscribe({
      error: () => this.toast.error('TC not saved', 'The child is admitted, but the TC file could not be saved. Upload it under Edit → Documents.')
    });
  }

  /** India: the child's fee plan (term invoices), then optionally tell the parents. */
  private saveFees(): void {
    const typedTuition = this.fees.tuition != null && this.fees.tuition !== this.quote?.tuition ? Number(this.fees.tuition) : null;
    this.feeApi.createPlan({
      studentId: this.childId!, academicYearId: this.fees.yearId!, classId: this.child.classId || null,
      tuitionFee: typedTuition ?? (this.quote?.tuition == null ? Number(this.fees.tuition) || 0 : null),
      discount: this.discountAmount,
      discountReason: this.discountAmount > 0 ? (this.fees.discountReason.trim() || null) : null,
      transportItemId: this.fees.transportItemId, transportFee: null, notes: null,
      admissionItemIds: [...this.fees.admissionItemIds]
    }).subscribe({
      next: r => {
        this.fees.done = true;
        if (!this.fees.sendNow || r.invoiceIds.length === 0) { this.finish(' Fees set for ' + this.yearName + '.'); return; }
        this.feeApi.sendInvoices(r.invoiceIds).subscribe({
          next: s => this.finish(` Fees set for ${this.yearName}; ${s.sent} invoice${s.sent === 1 ? '' : 's'} sent to the parents.`),
          error: () => this.finish(` Fees set for ${this.yearName}, but the invoices could not be sent — send them from Fee Invoices.`)
        });
      },
      error: err => this.fail(`The child is saved, but the fees were not: ${err?.error?.message ?? 'please try again.'} ` +
        'Fix this and press Save again, or untick "Set the fees now" and set them later under Fee Collection.')
    });
  }

  private finish(extra: string): void {
    const invited = this.sides.filter(s => this.side[s].mode === 'new' && this.side[s].invite && this.side[s].email?.trim());
    const message = `${this.child.fullName.trim()} is ${this.isIndia ? 'admitted' : 'registered'}`
      + (this.givenAdmissionNo ? ` (admission no. ${this.givenAdmissionNo})` : '')
      + (invited.length ? ` and the app login invite was emailed to the ${invited.map(s => s.toLowerCase()).join(' and ')}.` : '.')
      + extra;
    const sent = [this.whatsAppQueued > 0 ? 'WhatsApp' : '', this.smsQueued > 0 ? 'SMS' : ''].filter(Boolean);
    if (sent.length || !this.isIndia || !this.notifyParents || this.childId == null) {
      this.closeSaved(message + (sent.length ? ` "Admission confirmed" is on its way to the parents (${sent.join(' and ')}).` : ''));
      return;
    }
    // Not sent automatically: WhatsApp not connected / no template (→ send by hand) or no parent's mobile number
    this.wa.admission(this.childId).subscribe({
      next: r => {
        if (r.auto || r.manual.length === 0) {
          this.closeSaved(message + (r.manual.length === 0 ? ' No WhatsApp message: no parent has a mobile number.' : ''));
          return;
        }
        this.saving = false;
        this.done = { message, manual: r.manual };
        this.cdr.markForCheck();
      },
      error: () => this.closeSaved(message)
    });
  }

  /** Saved: the success message, and the wizard closes. */
  private closeSaved(message: string): void {
    this.saving = false;
    this.toast.success(this.isIndia ? 'Admitted' : 'Registered', message);
    this.closed.emit(true);
  }

  /** "Open in WhatsApp" pressed for a parent: marked so the office sees who is done. */
  opened = new Set<number>();

  private fail(message: string): void {
    this.saving = false;
    const saved = this.sides.filter(s => this.side[s].mode === 'new' && this.side[s].createdId != null);
    this.error = message + (saved.length ? ` (The ${saved.map(s => s.toLowerCase()).join(' and ')} ${saved.length > 1 ? 'are' : 'is'} already saved — fix this and press Save again.)` : '');
    this.cdr.markForCheck();
  }

  close(): void {
    // Parents saved but no child: still a change worth reloading for
    this.closed.emit(this.childId != null || this.sides.some(s => this.side[s].createdId != null));
  }
}
