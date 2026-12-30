import { Component, EventEmitter, Input, OnInit, Output, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SchoolService, SchoolClass, StudentSave, ParentRecord, AdmissionDetails, SESSION_TYPES } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { splitPhone, phoneProblem } from '../../../../shared/phone';
import { country } from '../../../../core/country';
import { AdmissionService, AdmissionOptions, TcReadResult, emptyAdmission, shrinkPhoto } from '../../../../core/services/admission.service';
import { FeeStructureService } from '../../../../core/services/fee-structure.service';
import { FeePlanState } from '../fee-plan-form/fee-plan';
import { FeePlanFormComponent } from '../fee-plan-form/fee-plan-form.component';
import { admissionProblemField } from '../../../../shared/india-ids';
import { AdmissionFieldsComponent } from '../admission-fields/admission-fields.component';
import { EnquiryAdmission, EnquiryService } from '../../../../core/services/enquiry.service';
import { BusRoute, TransportService } from '../../../../core/services/transport.service';
import { BusStops, BusStopsPickerComponent, findStop } from '../bus-child/bus-stops-picker.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { WhatsAppManual, WhatsAppService, whatsAppChatUrl } from '../../../../core/services/whatsapp.service';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { dobProblem, focusField } from '../../../../core/services/school-day.service';
type Side = 'Mother' | 'Father';
type Mode = 'existing' | 'new' | 'none';

interface ParentStep {
  mode: Mode;
  existingId: number | null;
  search: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  /** India (admission form). */
  qualification: string;
  occupation: string;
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
 * the wizard ends on a page with "Send" for each parent instead.
 */
@Component({
  selector: 'app-registration-wizard',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, PhoneInputComponent, AdmissionFieldsComponent, FeePlanFormComponent, MoneyPipe, BusStopsPickerComponent],
  templateUrl: './registration-wizard.component.html',
  styleUrls: ['../../school-shared.scss', './registration-wizard.component.scss']
})
export class RegistrationWizardComponent implements OnInit {
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  /** Closed; `saved` is true when a child was registered. */
  @Output() closed = new EventEmitter<boolean>();
  /** India: opened with Admit on an enquiry; its details fill the form and saving closes it. */
  @Input() enquiryId: number | null = null;
  private enquiries = inject(EnquiryService);
  enquiry: EnquiryAdmission | null = null;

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
  admission: AdmissionDetails | null = this.isIndia ? emptyAdmission() : null;
  admissionOptions: AdmissionOptions | null = null;
  /** Saved child (India: kept so a failed fee step can be retried without adding the child twice). */
  childId: number | null = null;
  /** The yearly fees (also used by "Set fees" later on). */
  fees = new FeePlanState(inject(FeeStructureService), () => this.cdr.markForCheck());
  // ── India: "admission confirmed" on WhatsApp ──
  private wa = inject(WhatsAppService);
  readonly chatUrl = whatsAppChatUrl;
  notifyParents = true;
  /** Messages queued by the server when the child was saved. */
  private whatsAppQueued = 0;
  private smsQueued = 0;
  /** Saved, WhatsApp not sent automatically: the office sends each parent's message by hand. */
  done: { message: string; manual: WhatsAppManual[] } | null = null;

  /** Steps: India Child · Parents · Fees · Check; elsewhere Child · Parents · Check. */
  get lastStep(): number { return this.isIndia ? 4 : 3; }
  // ── India: school bus, chosen with the fees (its stop picks the transport slab) ──
  private transport = inject(TransportService);
  busRoutes: BusRoute[] = [];
  bus: BusStops = { morning: null, evening: null };
  private busSaved = false;

  get busBranch(): number | null | undefined { return this.classes.find(c => c.id === this.child.classId)?.branchId; }
  get anyBus(): boolean { return this.busRoutes.some(r => r.isActive && (this.busBranch === undefined || r.branchId === this.busBranch)); }
  get busText(): string {
    const m = findStop(this.busRoutes, this.bus.morning), e = findStop(this.busRoutes, this.bus.evening);
    const one = (x: typeof m) => x ? `${x.route.name}, ${x.stop.name}` : 'no bus';
    return !m && !e ? '' : m?.stop.id === e?.stop.id ? one(m) : `Morning: ${one(m)}. Evening: ${one(e)}`;
  }

  /** The slab that goes with the stops (the dearer one of two); the office can still change it below. */
  busPicked(b: BusStops): void {
    this.bus = b;
    const names = [b.morning, b.evening].map(id => findStop(this.busRoutes, id)?.stop.slabName?.trim().toLowerCase()).filter(Boolean);
    const slab = this.fees.transportItems.filter(i => names.includes(i.name.trim().toLowerCase())).sort((x, y) => y.amount - x.amount)[0];
    if (slab) this.fees.transportItemId = slab.id!;
    else if (!b.morning && !b.evening) this.fees.transportItemId = null;
  }

  get feesStep(): number { return this.isIndia ? 3 : -1; }

  ngOnInit(): void {
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
    this.school.getParents().subscribe({ next: p => { this.parents = p.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
    if (this.isIndia)
      this.admissionApi.options().subscribe({ next: o => { this.admissionOptions = o; this.refreshAdmissionNo(); this.cdr.markForCheck(); }, error: () => {} });
    if (this.isIndia)
      this.transport.get().subscribe({ next: d => { this.busRoutes = d.routes; this.cdr.markForCheck(); }, error: () => {} });
    if (this.isIndia && this.enquiryId != null)
      this.enquiries.forAdmission(this.enquiryId).subscribe({
        next: e => this.fillFromEnquiry(e),
        error: err => { this.error = (err?.error?.message ?? 'The enquiry could not be read.') + ' Close this form and open the enquiry again.'; this.cdr.markForCheck(); }
      });
  }

  private fillFromEnquiry(e: EnquiryAdmission): void {
    this.enquiry = e;
    if (e.childName) this.child.fullName = e.childName;
    this.child.dateOfBirth = e.dateOfBirth;
    this.child.classId = e.classId;
    if (this.admission && e.presentSchool) this.admission.previousSchool = e.presentSchool;
    if (e.relation === 'Mother' || e.relation === 'Father') {
      const p = this.side[e.relation];
      if (e.parentId != null) { p.mode = 'existing'; p.existingId = e.parentId; }   // a brother or sister is in the school
      else { p.fullName = e.parentName; p.phone = e.mobile; }
    } else {
      this.child.emergencyContactName = e.parentName;
      this.child.emergencyContactPhone = e.mobile;
    }
    this.refreshAdmissionNo();
    this.cdr.markForCheck();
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

  private blankParent(): ParentStep {
    return { mode: 'new', existingId: null, search: '', fullName: '', email: null, phone: null, qualification: '', occupation: '', invite: true, createdId: null };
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
      // Aadhaar, PEN, APAAR, PIN: the problem is shown under the box
      const wrong = this.admission ? admissionProblemField(this.admission) : null;
      if (wrong) { focusField(wrong); return; }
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
      if (!this.fees.quote?.structure) { this.error = 'There is no fee structure for this year. Untick "Set the fees now" to add them later.'; return; }
      if (this.fees.problem) { this.error = this.fees.problem; return; }
    }
    this.step++;
    // Entering the fees: (re)load the structure for the child's class
    if (this.step === this.feesStep) this.fees.open(this.child.classId, this.className(this.child.classId));
  }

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
      relationship: s, isActive: true, studentIds: null, createLogin: p.invite && !!p.email?.trim(),
      ...(this.isIndia ? { details: { qualification: p.qualification.trim() || null, occupation: p.occupation.trim() || null, annualIncome: null } } : {})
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
    if (this.childId != null) { this.saveBus(); return; }   // a retry after the bus or the fees failed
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
      notifyParents: this.isIndia && this.notifyParents,
      ...(this.enquiry ? { enquiryId: this.enquiry.id } : {})
    }).subscribe({
      next: r => {
        this.childId = r.id;
        this.whatsAppQueued = r.whatsAppQueued ?? 0;
        this.smsQueued = r.smsQueued ?? 0;
        this.saveTcDocument();
        this.givenAdmissionNo = (this.autoAdmissionNo || !this.child.admissionNo) && r.admissionNo ? r.admissionNo : null;
        this.saveBus();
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

  /** India: the bus stops, then the fees. */
  private saveBus(): void {
    const next = () => {
      if (this.isIndia && this.fees.enabled && this.fees.quote?.structure && !this.fees.done) this.saveFees(); else this.finish('');
    };
    if (this.busSaved || (!this.bus.morning && !this.bus.evening)) { next(); return; }
    this.transport.assign([this.childId!], this.bus.morning, this.bus.evening).subscribe({
      next: r => { this.busSaved = true; if (r.warning) this.toast.warning('Bus is full', r.warning); next(); },
      error: err => this.fail(`The child is saved, but the school bus was not: ${err?.error?.message ?? 'please try again.'} Fix this and press Save again.`)
    });
  }

  /** India: the child's fee plan (term invoices), then optionally tell the parents. */
  private saveFees(): void {
    this.fees.save(this.childId!).subscribe({
      next: r => {
        if (!this.fees.sendNow || r.invoiceIds.length === 0) { this.finish(' Fees set for ' + this.fees.yearName + '.'); return; }
        this.fees.send(r.invoiceIds).subscribe({
          next: sent => this.finish(` Fees set for ${this.fees.yearName}; ${sent} invoice${sent === 1 ? '' : 's'} sent to the parents.`),
          error: () => this.finish(` Fees set for ${this.fees.yearName}, but the invoices could not be sent — send them from Fee Invoices.`)
        });
      },
      error: err => this.fail(`The child is saved, but the fees were not: ${err?.error?.message ?? 'please try again.'} ` +
        'Fix this and press Save again, or untick "Set the fees now" and set them later (Edit the child → Fees).')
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
    // Not sent: WhatsApp not connected (→ send by hand), connected without this template, or no parent's mobile number
    this.wa.admission(this.childId).subscribe({
      next: r => {
        if (r.auto || r.manual.length === 0) {
          this.closeSaved(message + (r.manual.length === 0 ? ' No WhatsApp message: no parent has a mobile number.' : ''));
          return;
        }
        if (r.connected) {
          this.closeSaved(message + ' No WhatsApp message: add the "admission confirmed" template name in Master → WhatsApp & SMS.');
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

  /** "Send" pressed for a parent: marked so the office sees who is done. */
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
