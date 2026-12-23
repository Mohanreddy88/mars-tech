import { Observable, map, tap } from 'rxjs';
import { FeePlan, FeeQuote, FeeStructureService, StructureItem, StructureTerm, splitByPercent } from '../../../../core/services/fee-structure.service';

/**
 * A child's yearly fees as chosen in <app-fee-plan-form>: year, tuition (prefilled from the class), discount
 * on tuition, transport, one-time fees and deposit. Kept by the page (New admission wizard, "Set fees"
 * window) so going back and forth doesn't lose what was typed.
 */
export class FeePlanState {
  /** New admission: set the fees now (off = later, on the child or in Fee Collection). */
  enabled = true;
  yearId: number | null = null;
  /** Yearly tuition; prefilled from the class, the office may type another amount. */
  tuition: number | null = null;
  discountMode: 'amount' | 'percent' = 'amount';
  discountValue: number | null = null;
  discountReason = '';
  transportItemId: number | null = null;
  /** One-time fees and the deposit ticked to bill now. */
  admissionItemIds = new Set<number>();
  sendNow = true;
  /** Saved: a retry doesn't add them twice. */
  done = false;

  quote: FeeQuote | null = null;
  loading = false;
  error = '';
  classId: number | null = null;
  className = '';
  private loadedFor: number | null | undefined = undefined;

  /** `changed` is called after something loaded (the page's change detection). */
  constructor(private api: FeeStructureService, private changed: () => void) {}

  /** Loads the fee structure for the child's class, unless it is already there. */
  open(classId: number | null, className: string): void {
    this.className = className;
    if (this.done || (this.quote && this.loadedFor === classId)) return;
    this.classId = classId;
    this.loadedFor = classId;
    this.load();
  }

  load(): void {
    this.loading = true;
    this.error = '';
    this.api.quote(this.yearId, this.classId).subscribe({
      next: q => {
        this.quote = q;
        this.loading = false;
        this.yearId = q.yearId;
        this.tuition = q.tuition;
        // Every one-time fee and deposit is ticked to start with
        this.admissionItemIds = new Set(this.admissionItems.map(i => i.id!).filter(id => id != null));
        if (this.transportItemId && !this.transportItems.some(i => i.id === this.transportItemId)) this.transportItemId = null;
        this.changed();
      },
      error: err => { this.loading = false; this.loadedFor = undefined; this.error = err?.error?.message ?? 'Could not load the fee structure.'; this.changed(); }
    });
  }

  get transportItems(): StructureItem[] { return this.quote?.structure?.items.filter(i => i.kind === 'Transport') ?? []; }
  get admissionItems(): StructureItem[] { return this.quote?.structure?.items.filter(i => i.kind !== 'Transport') ?? []; }
  get tuitionTerms(): StructureTerm[] { return this.quote?.structure?.terms.filter(t => t.category === 'Tuition') ?? []; }
  get transportTerms(): StructureTerm[] { return this.quote?.structure?.terms.filter(t => t.category === 'Transport') ?? []; }

  toggleAdmissionItem(id: number, on: boolean): void { on ? this.admissionItemIds.add(id) : this.admissionItemIds.delete(id); }

  get tuitionAmount(): number { return Math.max(0, Number(this.tuition) || 0); }
  get discountAmount(): number {
    const v = Math.max(0, Number(this.discountValue) || 0);
    const d = this.discountMode === 'percent' ? Math.round(this.tuitionAmount * Math.min(v, 100) / 100) : v;
    return Math.min(d, this.tuitionAmount);
  }
  get netTuition(): number { return this.tuitionAmount - this.discountAmount; }
  get transportAmount(): number { return this.transportItems.find(i => i.id === this.transportItemId)?.amount ?? 0; }
  get admissionAmount(): number { return this.admissionItems.filter(i => this.admissionItemIds.has(i.id!)).reduce((a, i) => a + i.amount, 0); }
  get yearTotal(): number { return this.netTuition + this.transportAmount + this.admissionAmount; }
  get tuitionShares(): number[] { return splitByPercent(this.netTuition, this.tuitionTerms.map(t => t.percent)); }
  get transportShares(): number[] { return splitByPercent(this.transportAmount, this.transportTerms.map(t => t.percent)); }
  get yearName(): string { return this.quote?.years.find(y => y.id === this.yearId)?.name ?? ''; }

  /** What still has to be put right before saving; '' = fine. */
  get problem(): string {
    if (!this.quote?.structure) return 'There is no fee structure for this year. Add it under Fees Master → Fee Structure first.';
    if (this.tuition == null || this.tuition < 0) return 'Enter the yearly tuition fee.';
    const v = Number(this.discountValue) || 0;
    if (v < 0) return 'The discount can\'t be below 0.';
    if (this.discountMode === 'percent' && v > 100) return 'The discount can be at most 100%.';
    if (this.discountMode === 'amount' && v > this.tuitionAmount) return 'The discount can\'t be more than the tuition fee.';
    return '';
  }

  /** Makes the child's fee plan (term invoices). */
  save(studentId: number): Observable<{ plan: FeePlan; invoiceIds: number[] }> {
    const typed = this.tuition != null && this.tuition !== this.quote?.tuition ? Number(this.tuition) : null;
    return this.api.createPlan({
      studentId, academicYearId: this.yearId!, classId: this.classId || null,
      tuitionFee: typed ?? (this.quote?.tuition == null ? Number(this.tuition) || 0 : null),
      discount: this.discountAmount,
      discountReason: this.discountAmount > 0 ? (this.discountReason.trim() || null) : null,
      transportItemId: this.transportItemId, transportFee: null, notes: null,
      admissionItemIds: [...this.admissionItemIds]
    }).pipe(tap(() => this.done = true));
  }

  /** Tells the parents (app, email) about the new invoices. */
  send(invoiceIds: number[]): Observable<number> { return this.api.sendInvoices(invoiceIds).pipe(map(r => r.sent)); }
}
