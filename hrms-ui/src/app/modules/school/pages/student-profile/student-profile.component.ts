import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule, Location } from '@angular/common';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SchoolService, Student, AdmissionDetails, ageText } from '../../../../core/services/school.service';
import { AdmissionService, StudentDocument, saveBlob } from '../../../../core/services/admission.service';
import { CertificateRow, CertificatesService, certificateLabel } from '../../../../core/services/certificates.service';
import { ToastService } from '../../../../core/services/toast.service';
import { country } from '../../../../core/country';
import { formatPhone } from '../../../../shared/phone';
import { BusRoute, ChildBus, TransportService } from '../../../../core/services/transport.service';
import { BusChildDialogComponent } from '../../components/bus-child/bus-child-dialog.component';
import { BusWaysComponent } from '../../components/bus-child/bus-ways.component';
import { SchoolAvatarComponent } from '../../../../shared/components/school-avatar/school-avatar.component';

/** A labelled value on the student's page ("—" when empty). */
interface Field { label: string; value: string | null | undefined; }

/**
 * Students → one student (admin): everything about the child on one page — details, admission form
 * (India), parents, brothers and sisters, documents — with Edit (the usual child form) and Back.
 */
@Component({
  selector: 'app-student-profile',
  standalone: true,
  imports: [CommonModule, RouterLink, SchoolAvatarComponent, BusWaysComponent, BusChildDialogComponent],
  template: `
    <div class="school-page">
      <button type="button" class="btn btn-link back" (click)="back()"><i class="bi bi-arrow-left"></i> All students</button>

      @if (loading) {
        <div class="p-5 text-center text-muted"><span class="spinner-border spinner-border-sm me-1"></span> Loading…</div>
      } @else if (!s) {
        <div class="alert alert-warning">{{ error || 'Student not found.' }}</div>
      } @else {
        <!-- Head card: photo, name, admission no., class -->
        <div class="profile-head">
          <app-school-avatar kind="students" [id]="s.id" [version]="s.photoUpdatedAt" [name]="s.fullName" [gender]="s.gender" [size]="84" />
          <div class="head-main">
            <h3>{{ s.fullName }}
              @if (s.isActive) { <span class="badge bg-success-subtle text-success">Studying</span> }
              @else { <span class="badge bg-secondary-subtle text-secondary">Left</span> }
            </h3>
            <div class="chips">
              <span><i class="bi bi-hash"></i> {{ s.admissionNo ? 'Adm. no. ' + s.admissionNo : 'No admission no.' }}</span>
              <span><i class="bi bi-easel2"></i> {{ s.className || 'No class yet' }}{{ s.rollNo ? ' · Roll no. ' + s.rollNo : '' }}</span>
              @if (s.dateOfBirth) { <span><i class="bi bi-cake2"></i> {{ s.dateOfBirth | date: 'dd-MM-yyyy' }} ({{ age(s.dateOfBirth) }})</span> }
              @if (s.gender) { <span><i class="bi bi-person"></i> {{ s.gender }}</span> }
            </div>
          </div>
          <div class="head-actions">
            @if (isIndia) { <button class="btn btn-outline-primary me-2" (click)="certificate()"><i class="bi bi-award"></i> Issue certificate</button> }
            <button class="btn btn-primary" (click)="edit()"><i class="bi bi-pencil-square"></i> Edit</button>
          </div>
        </div>

        <div class="profile-grid">
          <!-- Details -->
          <section class="card-box">
            <h5><i class="bi bi-person-vcard"></i> {{ isIndia ? 'Student details' : 'Child details' }}</h5>
            <dl>
              @for (f of basics; track f.label) { <dt>{{ f.label }}</dt><dd>{{ f.value || '—' }}</dd> }
            </dl>
          </section>

          <!-- Parents -->
          <section class="card-box">
            <h5><i class="bi bi-people"></i> Parents</h5>
            @for (p of s.parents; track p.id) {
              <div class="person">
                <app-school-avatar kind="parents" [id]="p.id" [version]="p.photoUpdatedAt" [name]="p.fullName" [gender]="p.relationship" [size]="40" />
                <div>
                  <strong>{{ p.fullName }}</strong> <span class="muted">({{ p.relationship }})</span>
                  <div class="muted">
                    @if (p.phone) { <a [href]="'tel:' + p.phone"><i class="bi bi-telephone"></i> {{ phone(p.phone) }}</a> }
                    @if (p.email) { <span class="ms-2"><i class="bi bi-envelope"></i> {{ p.email }}</span> }
                  </div>
                  <div class="muted small">{{ p.hasLogin ? 'Has the parent app' : 'No app login yet' }}</div>
                </div>
              </div>
            } @empty { <p class="muted">No parents linked yet. Use Edit to link them.</p> }
            @if (s.noMotherOnRecord) { <p class="muted small mb-0">No mother on record.</p> }
            @if (s.noFatherOnRecord) { <p class="muted small mb-0">No father on record.</p> }

            @if (s.siblings?.length) {
              <h6>Brothers and sisters</h6>
              @for (b of s.siblings; track b.id) {
                <div class="sibling">
                  <a [routerLink]="['/school/student', b.id]">{{ b.fullName }}</a>
                  <span class="muted">{{ b.className || 'No class' }} · {{ b.via }}{{ b.isActive ? '' : ' · left' }}</span>
                </div>
              }
            }
          </section>

          <!-- India: admission form -->
          @if (isIndia) {
            <section class="card-box">
              <h5><i class="bi bi-journal-text"></i> Admission details</h5>
              @if (admission) {
                <dl>
                  @for (f of admissionFields; track f.label) { <dt>{{ f.label }}</dt><dd>{{ f.value || '—' }}</dd> }
                </dl>
              } @else { <p class="muted">Loading…</p> }
            </section>

            <section class="card-box">
              <h5><i class="bi bi-geo-alt"></i> Previous school and address</h5>
              @if (admission) {
                <dl>
                  @for (f of previousFields; track f.label) { <dt>{{ f.label }}</dt><dd>{{ f.value || '—' }}</dd> }
                </dl>
              }
            </section>

            <section class="card-box span-2">
              <h5><i class="bi bi-bus-front"></i> School bus
                @if (s.isActive && bus) { <button class="btn btn-sm btn-outline-primary ms-auto" (click)="editBus()">{{ bus.morning || bus.evening ? 'Change' : 'Add to bus' }}</button> }</h5>
              @if (bus) { <app-bus-ways [bus]="bus" /> } @else { <p class="muted mb-0">Loading…</p> }
            </section>

            <section class="card-box span-2">
              <h5><i class="bi bi-award"></i> Certificates</h5>
              @for (c of certificates; track c.type + c.id) {
                <div class="doc">
                  <i class="bi" [class.bi-file-earmark-text]="c.type === 'TC'" [class.bi-award]="c.type !== 'TC'"></i>
                  <div class="doc-main"><strong>{{ certificateLabel(c) }} {{ c.number }}</strong>
                    @if (c.isCancelled) { <span class="tag bad">Cancelled</span> }
                    <div class="muted">{{ c.issueDate | date: 'dd-MM-yyyy' }}{{ c.reason ? ' · ' + c.reason : '' }}</div></div>
                  <button class="btn btn-sm btn-outline-primary" (click)="printCertificate(c)"><i class="bi bi-printer"></i> Print</button>
                </div>
              } @empty { <p class="muted mb-0">No certificates issued yet.</p> }
            </section>

            <section class="card-box span-2">
              <h5><i class="bi bi-folder2-open"></i> Documents</h5>
              @for (d of documents; track d.id) {
                <div class="doc">
                  <i class="bi" [class.bi-file-earmark-pdf]="d.contentType === 'application/pdf'" [class.bi-file-earmark-image]="d.contentType !== 'application/pdf'"></i>
                  <div class="doc-main"><strong>{{ d.docType }}</strong> <span class="muted">{{ d.fileName }} · {{ d.uploadedAt | date: 'dd-MM-yyyy' }}</span></div>
                  <button class="btn btn-sm btn-outline-primary" (click)="download(d)" [disabled]="busyDoc === d.id">
                    @if (busyDoc === d.id) { <span class="spinner-border spinner-border-sm"></span> } @else { <i class="bi bi-download"></i> } Download
                  </button>
                </div>
              } @empty { <p class="muted mb-0">No documents uploaded. Use Edit → Documents to add birth certificate, TC, Aadhaar card…</p> }
            </section>
          }
        </div>
      }
    </div>
    @if (busRoutes && s && bus) {
      <app-bus-child-dialog [children]="[s]" [routes]="busRoutes" [stops]="{ morning: bus.morning?.stopId ?? null, evening: bus.evening?.stopId ?? null }" (closed)="busClosed($event)" />
    }
  `,
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .back { padding-left: 0; margin-bottom: 8px; }
    .profile-head {
      display: flex; align-items: center; gap: 18px; flex-wrap: wrap; background: #fff; border-radius: 16px; padding: 18px 20px;
      box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); margin-bottom: 16px;
    }
    .head-main { flex: 1 1 300px; min-width: 0; }
    .head-main h3 { margin: 0 0 8px; font-size: 22px; font-weight: 700; display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
    .head-main h3 .badge { font-size: 12px; }
    .chips { display: flex; flex-wrap: wrap; gap: 8px; }
    .chips span { background: var(--area-tint, #eef2ff); color: #1e293b; border-radius: 999px; padding: 4px 12px; font-size: 13px; }
    .chips i { color: var(--area, #1e3a8a); margin-right: 4px; }
    .profile-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 16px; }
    .card-box { background: #fff; border-radius: 16px; padding: 18px 20px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); }
    .card-box.span-2 { grid-column: 1 / -1; }
    .card-box h5 { font-size: 15px; font-weight: 700; margin: 0 0 14px; display: flex; align-items: center; gap: 8px; }
    .card-box h5 i { color: var(--area, #1e3a8a); }
    .card-box h6 { font-size: 13px; font-weight: 700; margin: 16px 0 8px; color: #334155; }
    dl { display: grid; grid-template-columns: minmax(130px, 40%) 1fr; gap: 8px 14px; margin: 0; font-size: 13.5px; }
    dt { color: #64748b; font-weight: 500; }
    dd { margin: 0; color: #0f172a; overflow-wrap: anywhere; }
    .person { display: flex; gap: 12px; align-items: flex-start; padding: 8px 0; border-bottom: 1px solid #f1f5f9; }
    .person:last-of-type { border-bottom: 0; }
    .muted { color: #64748b; font-size: 13px; }
    .muted a { color: inherit; text-decoration: none; }
    .sibling { display: flex; gap: 8px; align-items: baseline; padding: 3px 0; font-size: 13.5px; }
    .doc { display: flex; align-items: center; gap: 12px; padding: 8px 0; border-bottom: 1px solid #f1f5f9; }
    .doc > i { font-size: 22px; color: var(--area, #1e3a8a); }
    .doc-main { flex: 1; min-width: 0; font-size: 13.5px; }
  `]
})
export class StudentProfileComponent implements OnInit {
  private school = inject(SchoolService);
  private admissionApi = inject(AdmissionService);
  private certificatesApi = inject(CertificatesService);
  private transport = inject(TransportService);
  private toast = inject(ToastService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private location = inject(Location);
  private cdr = inject(ChangeDetectorRef);

  readonly isIndia = country().code === 'IN';
  readonly certificateLabel = certificateLabel;
  readonly age = ageText;
  readonly phone = formatPhone;

  s: Student | null = null;
  admission: AdmissionDetails | null = null;
  documents: StudentDocument[] = [];
  certificates: CertificateRow[] = [];
  bus: ChildBus | null = null;
  /** The bus window is open with these routes. */
  busRoutes: BusRoute[] | null = null;
  loading = true;
  error = '';
  busyDoc: number | null = null;

  /** Reached from another page of the app (Back can return there), not opened from a link or refresh. */
  private cameFromApp = !!this.router.lastSuccessfulNavigation()?.previousNavigation;

  ngOnInit(): void {
    // Sibling links reuse this page: load again when the id changes
    this.route.paramMap.subscribe(p => this.load(+(p.get('id') ?? 0)));
  }

  private load(id: number): void {
    this.loading = true;
    this.s = null;
    this.admission = null;
    this.documents = [];
    this.certificates = [];
    this.bus = this.busRoutes = null;
    this.school.getStudent(id).subscribe({
      next: s => { this.s = s; this.loading = false; this.cdr.markForCheck(); },
      error: err => { this.loading = false; this.error = err?.error?.message ?? 'Could not load the student.'; this.cdr.markForCheck(); }
    });
    if (this.isIndia) {
      this.admissionApi.details(id).subscribe({ next: a => { this.admission = a; this.cdr.markForCheck(); }, error: () => {} });
      this.loadBus(id);
      this.certificatesApi.of(id).subscribe({ next: c => { this.certificates = c; this.cdr.markForCheck(); }, error: () => {} });
      this.admissionApi.documents(id).subscribe({ next: d => { this.documents = d; this.cdr.markForCheck(); }, error: () => {} });
    }
  }

  private loadBus(id: number): void {
    this.transport.child(id).subscribe({ next: b => { if (id === this.s?.id || !this.s) { this.bus = b; this.cdr.markForCheck(); } }, error: () => {} });
  }

  editBus(): void {
    this.transport.get().subscribe({
      next: d => { this.busRoutes = d.routes; this.cdr.markForCheck(); },
      error: err => { this.toast.error('School bus', err?.error?.message ?? 'Could not load the bus routes.'); this.cdr.markForCheck(); }
    });
  }

  busClosed(saved: boolean): void { this.busRoutes = null; if (saved) this.loadBus(this.s!.id); }

  private date(v: string | null | undefined): string | null {
    const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(v ?? '');
    return m ? `${m[3]}-${m[2]}-${m[1]}` : null;
  }

  get basics(): Field[] {
    const s = this.s!;
    return [
      { label: this.isIndia ? 'Date of admission' : 'Joined on', value: this.date(s.joinedOn) },
      { label: 'Class teacher', value: s.classTeacherName },
      ...(this.isIndia ? [] : [{ label: 'Session', value: s.sessionType }]),
      ...(this.isIndia ? [] : [{ label: 'Emergency contact', value: [s.emergencyContactName, s.emergencyContactPhone ? formatPhone(s.emergencyContactPhone) : null].filter(Boolean).join(' · ') }]),
      { label: 'Medical notes', value: s.medicalNotes },
      { label: 'Notes', value: s.notes },
    ];
  }

  get admissionFields(): Field[] {
    const a = this.admission!;
    return [
      { label: 'Blood group', value: a.bloodGroup },
      { label: 'Religion', value: a.religion },
      { label: 'Category', value: [a.category, a.subCaste].filter(Boolean).join(' · ') + (a.isEws ? ' (EWS)' : '') },
      { label: 'Mother tongue', value: a.motherTongue },
      { label: 'Nationality', value: a.nationality },
      { label: 'Aadhaar', value: a.aadhaarMasked },
      { label: 'PEN', value: a.pen },
      { label: 'APAAR ID', value: a.apaarId },
      { label: 'Special needs (CWSN)', value: a.cwsn },
      { label: 'Identification marks', value: [a.identificationMark1, a.identificationMark2].filter(Boolean).join('; ') },
      { label: 'Class admitted to', value: a.admittedClass },
    ];
  }

  get previousFields(): Field[] {
    const a = this.admission!;
    return [
      { label: 'Previous school', value: a.previousSchool },
      { label: 'Class studied there', value: a.previousClass },
      { label: 'TC number', value: a.previousTcNo },
      { label: 'TC date', value: this.date(a.previousTcDate) },
      { label: 'Address', value: [a.addressLine, a.village, a.mandal, a.district, a.state, a.pinCode].filter(Boolean).join(', ') },
      ...(a.leftOn ? [{ label: 'Left on', value: this.date(a.leftOn) }, { label: 'Reason for leaving', value: a.leavingReason }] : []),
    ];
  }

  /** The usual child form (Admission → Students), which comes back here after saving or closing. */
  edit(): void {
    this.router.navigate(['/school/registrations/children'], { queryParams: { edit: this.s!.id, from: 'profile' } });
  }

  certificate(): void { this.router.navigate(['/school/certificates'], { queryParams: { tab: 'issue', student: this.s!.id } }); }

  printCertificate(c: CertificateRow): void {
    this.certificatesApi.pdf(c.type, [c.id]).subscribe({
      next: b => saveBlob(b, `${certificateLabel(c)}-${c.number.replace(/[^\w]+/g, '-')}-${c.studentName}.pdf`),
      error: () => this.toast.error('Certificate', 'Could not make the PDF.')
    });
  }

  back(): void {
    // Came from the list: go back to it (keeps its search); opened directly: open the list
    if (this.cameFromApp) this.location.back();
    else this.router.navigate(['/school/student-list']);
  }

  download(d: StudentDocument): void {
    this.busyDoc = d.id;
    this.admissionApi.downloadDocument(d.id).subscribe({
      next: b => { this.busyDoc = null; saveBlob(b, d.fileName); this.cdr.markForCheck(); },
      error: () => { this.busyDoc = null; this.toast.error('Download', 'Could not download the document.'); this.cdr.markForCheck(); }
    });
  }
}
