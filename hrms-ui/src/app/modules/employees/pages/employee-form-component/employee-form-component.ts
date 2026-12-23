import { Component, OnInit, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, FormGroup, ReactiveFormsModule, Validators, AbstractControl, ValidationErrors } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';

import { EmployeeService, EmployeeCreateResult } from '../../../../core/services/employee.service';
import { DepartmentService, Department } from '../../../../core/services/department.service';
import { BankService } from '../../../../core/services/bank.service';
import { ToastService } from '../../../../core/services/toast.service';
import { Bank } from '../../../../core/models/bank.model';
import { IdType } from '../../../../core/models/employee.model';
import { COUNTRIES_SORTED } from '../../../../core/data/countries';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { joinPhone, phoneParts, phoneValueProblem } from '../../../../shared/phone';
import { photoUrl } from '../../../../core/utils/photo-url';
import { MoneyInputDirective } from '../../../../shared/directives/money-input.directive';
import { country } from '../../../../core/country';
import { SchoolService } from '../../../../core/services/school.service';
import { BranchService, Branch } from '../../../../core/services/branch.service';

import { aadhaarProblem, formatAadhaar } from '../../../../shared/india-ids';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
/** NRIC: exactly 12 digits. Aadhaar: 12 digits with a check digit (shared/india-ids.ts). Passport: 8–10 letters or digits. Mobile: see shared/phone.ts. */
const NRIC_PATTERN     = /^\d{12}$/;
const PASSPORT_PATTERN = /^[A-Za-z0-9]{8,10}$/;
const PAN_PATTERN = /^[A-Z]{5}[0-9]{4}[A-Z]$/;
const MIN_AGE          = 15;   // minimum working age in Malaysia (same rule as the API)

/** yyyy-mm-dd of a Date in local time, for <input type="date">. */
function isoDate(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** Date of birth: not in the future, at least MIN_AGE years old, not more than 100 years ago. */
function dobValidator(c: AbstractControl): ValidationErrors | null {
  if (!c.value) return null;   // "required" handles an empty value
  const dob = new Date(c.value + 'T00:00:00');
  if (isNaN(dob.getTime())) return { dob: 'Enter a valid date' };
  const today = new Date(); today.setHours(0, 0, 0, 0);
  if (dob > today) return { dob: "Date of birth can't be in the future" };
  const youngest = new Date(today); youngest.setFullYear(today.getFullYear() - MIN_AGE);
  if (dob > youngest) return { dob: `Employee must be at least ${MIN_AGE} years old` };
  const oldest = new Date(today); oldest.setFullYear(today.getFullYear() - 100);
  if (dob < oldest) return { dob: 'Check the date of birth (over 100 years ago)' };
  return null;
}

/** Birth date from a Malaysian NRIC (YYMMDD…), or null if the first 6 digits are not a real date. */
function dobFromNric(nric: string): string | null {
  if (!/^\d{12}$/.test(nric)) return null;
  const yy = +nric.slice(0, 2), mm = +nric.slice(2, 4), dd = +nric.slice(4, 6);
  const nowYY = new Date().getFullYear() % 100;
  const year = yy > nowYY ? 1900 + yy : 2000 + yy;   // e.g. 90 → 1990, 05 → 2005
  const d = new Date(year, mm - 1, dd);
  if (d.getFullYear() !== year || d.getMonth() !== mm - 1 || d.getDate() !== dd) return null;
  return isoDate(d);
}

/**
 * EmployeeFormComponent — handles both Add and Edit employee workflows.
 *
 * - On /employees/add  → creates a new employee
 * - On /employees/edit/:id → loads existing employee and updates it
 *
 * New fields: IcPassport, TaxNumber, BankId (dropdown), AccountNumber
 */
@Component({
  selector: 'app-employee-form-component',
  standalone: true,
  imports: [DateInputComponent, CommonModule, ReactiveFormsModule, MoneyInputDirective, PhoneInputComponent],
  templateUrl: './employee-form-component.html',
  styleUrls: ['./employee-form-component.scss']
})
export class EmployeeFormComponent implements OnInit {

  form!: FormGroup;
  isEdit    = false;
  employeeId: number | null = null;
  loading   = false;   // true while loading employee data for edit
  saving    = false;   // true while the save API call is in flight
  departments: Department[] = [];  // populated from Department master for the dropdown
  banks: Bank[] = [];  // populated from BankMaster for the dropdown
  uploading = false;   // true while uploading profile picture
  profilePictureUrl: string | null = null;  // Preview URL for uploaded image
  readonly countries = COUNTRIES_SORTED;   // passport country dropdown
  readonly currency = country().currencySymbol;   // "RM" / "₹" for the salary label
  /** School features on: the page talks about staff instead of employees. */
  isSchool = false;
  /** School groups: the head office picks the branch a person works in (a branch admin's staff are in their branch). */
  branches: Branch[] = [];
  get showBranch(): boolean { return this.branches.length > 0 && !this.branchService.isBranchAdmin; }
  get noun(): string { return this.isSchool ? 'Teacher/Staff' : 'Employee'; }

  constructor(
    private fb: FormBuilder,
    private route: ActivatedRoute,
    private router: Router,
    private employeeService: EmployeeService,
    private departmentService: DepartmentService,
    private bankService: BankService,
    private toast: ToastService,
    private cdr: ChangeDetectorRef,
    private schoolService: SchoolService,
    private branchService: BranchService
  ) {}

  ngOnInit(): void {
    this.schoolService.me$.subscribe(me => { this.isSchool = !!me?.enabled; this.cdr.markForCheck(); });
    this.schoolService.loadMe().subscribe();

    // Build the reactive form with all fields including new ones
    this.form = this.fb.group({
      name:           ['', [Validators.required]],
      email:          ['', [Validators.required, Validators.email]],
      // Country code + number in one box ("+60123456789"); saved as phoneCountryCode + phone
      mobile:         [null as string | null, [Validators.required, (c: AbstractControl): ValidationErrors | null => {
        const p = phoneValueProblem(c.value);
        return p ? { phone: p } : null;
      }]],
      departmentId:   [null, [Validators.required]],  // Changed to departmentId FK
      designation:    ['', [Validators.required]],
      joinDate:       ['', [Validators.required]],
      salary:         [0,  [Validators.required, Validators.min(0)]],
      isActive:       [true],
      idType:         [(country().code === 'IN' ? 'Aadhaar' : 'NRIC') as IdType, [Validators.required]],
      icPassport:     [''],    // NRIC or passport number — rules set by applyIdType()
      idCountry:      [{ value: 'Malaysia', disabled: true }],
      dateOfBirth:    ['', [Validators.required, dobValidator]],
      taxNumber:      ['', country().code === 'IN' ? [Validators.pattern(PAN_PATTERN)] : []],    // Tax Identification Number
      bankId:         [null],  // FK to BankMaster
      accountNumber:  [''],    // Bank account number
      profilePicture: [''],    // Profile picture URL/path
      gender:         [''],    // Male / Female / Other
      // Optional EPF rates for this employee only (empty = company rate from Statutory Rates)
      epfEmployeeRateOverride: [null as number | null, [Validators.min(0), Validators.max(100)]],
      epfEmployerRateOverride: [null as number | null, [Validators.min(0), Validators.max(100)]],
      // India payroll: PF UAN, ESI number, Basic + DA (PF wages), PF opt-out
      uan:            ['', [Validators.pattern(/^\d{12}$/)]],
      esiNumber:      ['', [Validators.pattern(/^(\d{10}|\d{17})$/)]],
      pfBasicDa:      [null as number | null, [Validators.min(0)]],
      pfOptOut:       [false],
      branchId:       [null as number | null]   // school groups
    });

    // NRIC ↔ Passport: switch the number rules and the country field
    this.applyIdType(this.form.get('idType')!.value);
    this.form.get('idType')!.valueChanges.subscribe((type: IdType) => {
      this.form.patchValue({ icPassport: '' }, { emitEvent: false });   // formats differ — start again
      this.applyIdType(type, true);
    });

    // Load active departments and banks for the dropdowns regardless of add/edit mode
    this.loadDepartments();
    this.loadBanks();

    // Determine if this is an edit operation by checking route params
    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.isEdit    = true;
      this.employeeId = Number(id);
      this.loadEmployee(this.employeeId);
    }

    // School groups: the branch list; new staff start in the branch shown at the top
    this.branchService.load().subscribe(i => {
      this.branches = (i?.branches ?? []).filter(b => b.isActive);
      if (!this.isEdit && this.form.value.branchId == null) this.form.patchValue({ branchId: this.branchService.currentBranchId });
      this.cdr.markForCheck();
    });
  }

  /** Convenience getter for easy template access to form controls */
  get f() { return this.form.controls; }

  /** Empty EPF override field = use the company rate (null). */
  private optionalRate(v: unknown): number | null {
    return v === null || v === undefined || v === '' || isNaN(+v) ? null : +v;
  }

  /**
   * Loads the active department list from the API.
   * Used to populate the Department dropdown in the form.
   */
  loadDepartments(): void {
    this.departmentService.getActive().subscribe({
      next:  (data) => { this.departments = data; this.cdr.detectChanges(); },
      error: ()     => { this.toast.warning('Departments', 'Could not load department list.'); }
    });
  }

  /**
   * Loads the active bank list from the API.
   * Used to populate the Bank dropdown in the form.
   */
  loadBanks(): void {
    this.bankService.getActive().subscribe({
      next:  (data) => { this.banks = data; this.cdr.detectChanges(); },
      error: ()     => { this.toast.warning('Banks', 'Could not load bank list.'); }
    });
  }

  /**
   * Loads an existing employee by ID and patches the form values.
   * Only called in edit mode.
   */
  loadEmployee(id: number): void {
    this.loading = true;
    this.employeeService.getById(id).subscribe({
      next: (emp) => {
        // Patch all form fields from the API response
        this.form.patchValue({
          ...emp,
          // API returns ISO datetime — strip time part for the date input
          joinDate:       emp.joinDate ? emp.joinDate.split('T')[0] : '',
          dateOfBirth:    emp.dateOfBirth ? emp.dateOfBirth.split('T')[0] : '',
          // Ensure null FKs are handled correctly
          departmentId:   emp.departmentId ?? null,
          bankId:         emp.bankId ?? null,
          profilePicture: emp.profilePicture ?? '',
          gender:         emp.gender ?? '',
          idType:         emp.idType || this.defaultIdType,
          mobile:         joinPhone(emp.phoneCountryCode, emp.phone)
        }, { emitEvent: false });
        this.savedAadhaar = emp.idType === 'Aadhaar' ? emp.icPassport : null;
        this.applyIdType(emp.idType || this.defaultIdType);
        if (emp.idType === 'Passport') this.form.get('idCountry')!.setValue(emp.idCountry ?? '');
        // Set preview URL for existing profile picture
        this.profilePictureUrl = photoUrl(emp.profilePicture);
        this.loading = false;
        this.cdr.detectChanges(); // force view to re-render with loaded data
      },
      error: () => {
        this.toast.error('Load Failed', `Could not load ${this.noun.toLowerCase()} data.`);
        this.loading = false;
        this.cdr.detectChanges();
      }
    });
  }

  /**
   * Submits the form — creates or updates depending on isEdit flag.
   * Shows a toast on success or failure.
   */
  onSubmit(): void {
    if (this.form.invalid) {
      // Mark all fields touched so validation messages appear
      this.form.markAllAsTouched();
      this.toast.warning('Validation Error', 'Please fill all required fields correctly.');
      return;
    }

    this.saving = true;

    const raw = this.form.getRawValue();   // includes the disabled country field

    // Build strongly-typed payload matching EmployeeRequest on the API
    const payload = {
      name:           raw.name,
      email:          raw.email,
      phone:          phoneParts(raw.mobile).number,
      phoneCountryCode: phoneParts(raw.mobile).code,
      idType:         raw.idType,
      idCountry:      raw.idCountry ?? '',
      dateOfBirth:    raw.dateOfBirth || null,
      departmentId:   raw.departmentId   ?? null,  // Changed to departmentId
      designation:    raw.designation,
      joinDate:       raw.joinDate,
      salary:         +raw.salary,
      isActive:       raw.isActive,
      icPassport:     raw.icPassport     ?? '',
      // India: the PAN is also the tax number (TDS)
      taxNumber:      raw.idType === 'PAN' && !raw.taxNumber ? raw.icPassport : (raw.taxNumber ?? ''),
      bankId:         raw.bankId         ?? null,
      accountNumber:  raw.accountNumber  ?? '',
      profilePicture: raw.profilePicture ?? '',
      gender:         raw.gender         ?? '',
      epfEmployeeRateOverride: this.optionalRate(raw.epfEmployeeRateOverride),
      epfEmployerRateOverride: this.optionalRate(raw.epfEmployerRateOverride),
      uan:            raw.uan?.trim() || null,
      esiNumber:      raw.esiNumber?.trim() || null,
      pfBasicDa:      raw.pfBasicDa === null || raw.pfBasicDa === '' ? null : +raw.pfBasicDa,
      pfOptOut:       !!raw.pfOptOut,
      // School groups: only when the head office sees the field (left out = unchanged)
      ...(this.showBranch ? { branchId: raw.branchId ?? 0 } : {})
    };

    // Shared success/error handlers
    const onSuccess = (res?: EmployeeCreateResult | void | { loginNote: string | null }) => {
      this.saving = false;
      const action = this.isEdit ? 'Updated' : 'Created';
      this.toast.success(`${this.noun} ${action}`, `${raw.name} has been ${action.toLowerCase()} successfully.`);
      if (res && 'userCreated' in res && res.userCreated) {
        if (res.welcomeEmailSent) {
          this.toast.success('Login email sent', `Username ${res.username}. A "Set my password" link was emailed to ${res.email}.`);
        } else {
          this.toast.warning('Login email not sent', `Username ${res.username}. Use the envelope button in the employee list to send it again.`);
        }
      } else if (res && 'loginNote' in res && res.loginNote) {
        this.toast.info('Login updated', res.loginNote.charAt(0).toUpperCase() + res.loginNote.slice(1) + '.');
      } else if (res && 'userAlreadyExists' in res && res.userAlreadyExists) {
        this.toast.info('Existing login', `${res.email} already has a login, so no new account was created.`);
      }
      this.router.navigate(['/employees']);
    };
    const onError = (err: any) => {
      this.saving = false;
      // Show the server's field message under that field too
      let field = err?.error?.field as string | undefined;
      if (field === 'phone' || field === 'phoneCountryCode') field = 'mobile';
      if (field && this.form.get(field)) {
        this.form.get(field)!.setErrors({ server: err.error.message });
        this.form.get(field)!.markAsTouched();
        this.cdr.detectChanges();
      }
      this.toast.error('Save Failed', err?.error?.message ?? `Failed to save ${this.noun.toLowerCase()}.`);
    };

    // Use if/else instead of ternary to avoid Observable union type mismatch
    if (this.isEdit && this.employeeId) {
      this.employeeService.update(this.employeeId, payload)
        .subscribe({ next: onSuccess, error: onError });
    } else {
      this.employeeService.create(payload)
        .subscribe({ next: onSuccess, error: onError });
    }
  }

  // ── Identification (NRIC / Passport) and mobile ─────────────────

  get isPassport(): boolean { return this.form.get('idType')!.value === 'Passport'; }
  get isPan(): boolean { return this.form.get('idType')!.value === 'PAN'; }

  /** India: PAN instead of NRIC, PF / ESI fields instead of the EPF rate overrides. */
  readonly isIndia = country().code === 'IN';
  get defaultIdType(): IdType { return this.isIndia ? 'Aadhaar' : 'NRIC'; }
  get isAadhaar(): boolean { return this.form.get('idType')!.value === 'Aadhaar'; }
  /** The masked Aadhaar number already saved ("XXXX XXXX 1234"): sent back as it is = not changed. */
  savedAadhaar: string | null = null;

  private aadhaarValidator = (c: AbstractControl): ValidationErrors | null => {
    if (!c.value || c.value === this.savedAadhaar) return null;
    const p = aadhaarProblem(c.value);
    return p ? { aadhaar: p } : null;
  };

  /** Clicking into the masked number starts a new one; leaving it empty keeps the saved one. */
  onIdFocus(): void { const c = this.form.get('icPassport')!; if (this.isAadhaar && this.savedAadhaar && c.value === this.savedAadhaar) c.setValue(''); }
  onIdBlur(): void { const c = this.form.get('icPassport')!; if (this.isAadhaar && this.savedAadhaar && !c.value) c.setValue(this.savedAadhaar); }

  /**
   * Aadhaar  → 12 digits with a check digit, country India (field disabled)
   * PAN      → ABCDE1234F, country India
   * NRIC     → 12 digits, country fixed to Malaysia (field disabled)
   * Passport → 8–10 letters/digits, country dropdown enabled and required
   */
  applyIdType(type: IdType, userChanged = false): void {
    const id      = this.form.get('icPassport')!;
    const country = this.form.get('idCountry')!;
    if (type === 'Aadhaar') {
      id.setValidators([Validators.required, this.aadhaarValidator]);
      country.clearValidators();
      country.setValue('India');
      country.disable({ emitEvent: false });
      if (userChanged && this.savedAadhaar) id.setValue(this.savedAadhaar, { emitEvent: false });
    } else if (type === 'PAN') {
      id.setValidators([Validators.required, Validators.pattern(PAN_PATTERN)]);
      country.clearValidators();
      country.setValue('India');
      country.disable({ emitEvent: false });
    } else if (type === 'Passport') {
      id.setValidators([Validators.required, Validators.pattern(PASSPORT_PATTERN)]);
      country.setValidators([Validators.required]);
      if (userChanged || country.value === 'Malaysia' || country.value === 'India') country.setValue('');
      country.enable({ emitEvent: false });
    } else {
      id.setValidators([Validators.required, Validators.pattern(NRIC_PATTERN)]);
      country.clearValidators();
      country.setValue('Malaysia');
      country.disable({ emitEvent: false });
    }
    id.updateValueAndValidity({ emitEvent: false });
    country.updateValueAndValidity({ emitEvent: false });
  }

  /** Typing filter: NRIC keeps digits only (max 12); passport keeps letters/digits in capitals (max 10). */
  onIdInput(): void {
    const ctrl = this.form.get('icPassport')!;
    const v = String(ctrl.value ?? '');
    if (this.isAadhaar) {
      const text = formatAadhaar(v);
      if (text !== v) ctrl.setValue(text);
      return;
    }
    const clean = this.isPassport || this.isPan
      ? v.replace(/[^A-Za-z0-9]/g, '').toUpperCase().slice(0, 10)
      : v.replace(/\D/g, '').slice(0, 12);
    if (clean !== v) ctrl.setValue(clean);

    // NRIC starts with the birth date (YYMMDD): fill Date of Birth when it is empty or was filled from the NRIC before
    if (!this.isPassport && !this.isPan) {
      const dob = dobFromNric(clean);
      const dobCtrl = this.form.get('dateOfBirth')!;
      if (dob && (!dobCtrl.value || dobCtrl.value === this.dobFilledFromNric)) {
        dobCtrl.setValue(dob);
        dobCtrl.markAsTouched();
        this.dobFilledFromNric = dob;
      }
    }
  }

  /** Last date of birth taken from the NRIC (so a later NRIC correction updates it, but a typed date is kept). */
  private dobFilledFromNric = '';

  /** Latest allowed date of birth (MIN_AGE years ago) for the date picker. */
  get maxDob(): string {
    const d = new Date(); d.setFullYear(d.getFullYear() - MIN_AGE);
    return isoDate(d);
  }

  /** Inline message under Date of Birth, or '' when it is valid. */
  get dobError(): string {
    const c = this.form.get('dateOfBirth')!;
    if (!c.errors) return '';
    if (c.errors['server']) return c.errors['server'];
    if (c.errors['required']) return 'Date of birth is required';
    return c.errors['dob'] ?? 'Enter a valid date';
  }

  get idLabel(): string { return this.isAadhaar ? 'Aadhaar number' : this.isPan ? 'PAN' : this.isPassport ? 'Passport number' : this.isIndia ? 'ID number' : 'NRIC / Passport No.'; }

  /** PAN box for TDS: capitals, letters and digits only. */
  onPanInput(): void {
    if (!this.isIndia) return;
    const c = this.form.get('taxNumber')!, v = String(c.value ?? '');
    const clean = v.replace(/[^A-Za-z0-9]/g, '').toUpperCase().slice(0, 10);
    if (clean !== v) c.setValue(clean);
  }

  /** Inline message under the ID number, or '' when it is valid. */
  get idError(): string {
    const c = this.form.get('icPassport')!;
    if (!c.errors) return '';
    if (c.errors['server']) return c.errors['server'];
    if (c.errors['required']) return `${this.idLabel} is required`;
    if (c.errors['aadhaar']) return c.errors['aadhaar'];
    if (this.isPan) return 'PAN has 10 characters: 5 letters, 4 digits, 1 letter';
    const len = String(c.value ?? '').length;
    return this.isPassport
      ? `Passport number must be 8–10 letters or numbers (${len} entered)`
      : `NRIC must be exactly 12 digits (${len} entered)`;
  }

  /** Inline message under the mobile number, or '' when it is valid. */
  get phoneError(): string {
    const c = this.form.get('mobile')!;
    if (!c.errors) return '';
    if (c.errors['server']) return c.errors['server'];
    if (c.errors['required']) return 'Mobile number is required';
    return c.errors['phone'] ?? 'Enter a valid mobile number';
  }

  /** Navigates back to the employee list without saving */
  cancel(): void {
    this.router.navigate(['/employees']);
  }

  /**
   * Handles profile picture file selection and upload
   */
  onFileSelected(event: any): void {
    const file = event.target.files?.[0];
    if (!file) return;

    // Validate file type
    const allowedTypes = ['image/jpeg', 'image/jpg', 'image/png', 'image/gif'];
    if (!allowedTypes.includes(file.type)) {
      this.toast.warning('Invalid File', 'Only JPG, PNG, and GIF images are allowed.');
      return;
    }

    // Validate file size (max 5MB)
    if (file.size > 5 * 1024 * 1024) {
      this.toast.warning('File Too Large', 'File size must not exceed 5MB.');
      return;
    }

    this.uploadFile(file);
  }

  /**
   * Uploads the selected file to the API
   */
  private uploadFile(file: File): void {
    this.uploading = true;
    const formData = new FormData();
    formData.append('file', file);

    this.employeeService.uploadProfilePicture(formData).subscribe({
      next: (response: any) => {
        this.profilePictureUrl = photoUrl(response.filePath);
        this.form.patchValue({ profilePicture: response.filePath });
        this.toast.success('Upload Success', 'Profile picture uploaded successfully.');
        this.uploading = false;
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.toast.error('Upload Failed', err?.error?.message ?? 'Failed to upload profile picture.');
        this.uploading = false;
        this.cdr.detectChanges();
      }
    });
  }

  /**
   * Removes the uploaded profile picture
   */
  removeProfilePicture(): void {
    this.profilePictureUrl = null;
    this.form.patchValue({ profilePicture: '' });
    this.toast.info('Removed', 'Profile picture removed.');
  }

  backToHome(): void {
    this.router.navigate(['/home']);
  }
}
