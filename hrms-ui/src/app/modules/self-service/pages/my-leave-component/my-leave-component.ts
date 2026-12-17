import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { SelfServiceService, LeaveBalanceResponse, LeaveRequest, LeaveType, LeaveRequestCreate } from '../../../../core/services/self-service.service';
import { LoadingService } from '../../../../core/services/loading.service';
import { ToastService } from '../../../../core/services/toast.service';
import { InputModalComponent } from '../../../../shared/components/input-modal/input-modal.component';
import { LeaveAttachmentService, LEAVE_DOC_ACCEPT } from '../../../../core/services/leave-attachment.service';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
/** Leave type code for medical leave (MC letter expected) */
const MEDICAL_CODE = 'ML';

@Component({
  selector: 'app-my-leave',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, InputModalComponent],
  templateUrl: './my-leave-component.html',
  styleUrl: './my-leave-component.scss'
})
export class MyLeaveComponent implements OnInit {
  leaveBalance: LeaveBalanceResponse | null = null;
  leaveRequests: LeaveRequest[] = [];
  selectedYear = new Date().getFullYear();
  selectedStatus = 'All';
  years: number[] = [];
  statusOptions = ['All', 'Pending', 'Approved', 'Rejected', 'Cancelled'];

  activeTab: 'balance' | 'requests' | 'newRequest' = 'balance';
  
  // New Leave Request Form
  leaveTypes: LeaveType[] = [];
  newLeaveRequest: LeaveRequestCreate = {
    leaveTypeId: 0,
    startDate: '',
    endDate: '',
    reason: ''
  };
  
  // MC letter / supporting document
  readonly docAccept = LEAVE_DOC_ACCEPT;
  newRequestFile: File | null = null;
  uploadingId: number | null = null;

  // Input modal state
  showInputModal = false;
  inputModalTitle = '';
  inputModalMessage = '';
  pendingCancelId: number | null = null;

  constructor(
    private selfServiceService: SelfServiceService,
    private loadingService: LoadingService,
    private toast: ToastService
  ,
    private router: Router,
    private attachments: LeaveAttachmentService
  ) {
    // Generate last 3 years
    const currentYear = new Date().getFullYear();
    for (let i = 0; i < 3; i++) {
      this.years.push(currentYear - i);
    }
  }

  ngOnInit(): void {
    // ?tab=new opens the request form (e.g. from the help chatbot's "Apply for leave")
    const tab = this.router.parseUrl(this.router.url).queryParams['tab'];
    if (tab === 'new') this.activeTab = 'newRequest';
    else if (tab === 'requests') this.activeTab = 'requests';
    this.loadLeaveBalance();
    this.loadLeaveRequests();
    this.loadLeaveTypes();
  }

  loadLeaveBalance(): void {
    this.loadingService.show();
    this.selfServiceService.getMyLeaveBalance(this.selectedYear)
      .subscribe({
        next: (data) => {
          this.leaveBalance = data;
          this.loadingService.hide();
        },
        error: (error) => {
          console.error('Error loading leave balance:', error);
          this.loadingService.hide();
          this.toast.error('Failed to Load Leave Balance', error.error?.message || 'Please try again.');
        }
      });
  }

  loadLeaveRequests(): void {
    this.loadingService.show();
    const status = this.selectedStatus === 'All' ? undefined : this.selectedStatus;
    this.selfServiceService.getMyLeaveRequests(status)
      .subscribe({
        next: (data) => {
          this.leaveRequests = data;
          this.loadingService.hide();
        },
        error: (error) => {
          console.error('Error loading leave requests:', error);
          this.loadingService.hide();
          this.toast.error('Failed to Load Leave Requests', error.error?.message || 'Please try again.');
        }
      });
  }

  onYearChange(): void {
    this.loadLeaveBalance();
  }

  onStatusChange(): void {
    this.loadLeaveRequests();
  }

  setTab(tab: 'balance' | 'requests' | 'newRequest'): void {
    this.activeTab = tab;
  }

  loadLeaveTypes(): void {
    this.selfServiceService.getActiveLeaveTypes()
      .subscribe({
        next: (data) => {
          this.leaveTypes = data;
        },
        error: (error) => {
          console.error('Error loading leave types:', error);
          this.toast.error('Failed to Load Leave Types', error.error?.message || 'Please try again.');
        }
      });
  }

  submitLeaveRequest(): void {
    // Validation
    if (!this.newLeaveRequest.leaveTypeId) {
      this.toast.warning('Validation Error', 'Please select a leave type');
      return;
    }
    if (!this.newLeaveRequest.startDate || !this.newLeaveRequest.endDate) {
      this.toast.warning('Validation Error', 'Please select start and end dates');
      return;
    }
    if (new Date(this.newLeaveRequest.endDate) < new Date(this.newLeaveRequest.startDate)) {
      this.toast.warning('Validation Error', 'End date cannot be before start date');
      return;
    }
    if (!this.newLeaveRequest.reason || this.newLeaveRequest.reason.trim().length < 5) {
      this.toast.warning('Validation Error', 'Please provide a reason (minimum 5 characters)');
      return;
    }

    if (this.newRequestFile) {
      const err = LeaveAttachmentService.validate(this.newRequestFile);
      if (err) { this.toast.warning('Document', err); return; }
    }

    this.loadingService.show();
    this.selfServiceService.submitLeaveRequest(this.newLeaveRequest)
      .subscribe({
        next: (response) => {
          this.loadingService.hide();
          this.toast.success('Leave Request Submitted!', 'Your leave request has been submitted successfully and is pending approval.');
          // Upload the MC letter / document chosen with the request
          if (this.newRequestFile && response?.id) {
            this.uploadDocument(response.id, this.newRequestFile);
            this.newRequestFile = null;
          }
          // Reset form
          this.newLeaveRequest = {
            leaveTypeId: 0,
            startDate: '',
            endDate: '',
            reason: ''
          };
          // Refresh data
          this.loadLeaveRequests();
          this.loadLeaveBalance();
          // Switch to requests tab
          this.activeTab = 'requests';
        },
        error: (error) => {
          console.error('Error submitting leave request:', error);
          this.loadingService.hide();
          this.toast.error('Submission Failed', error.error?.message || 'Failed to submit leave request. Please try again.');
        }
      });
  }

  cancelRequest(requestId: number): void {
    const request = this.leaveRequests.find(r => r.id === requestId);
    if (!request) return;
    
    if (!this.canCancelRequest(request.status)) {
      this.toast.warning('Cannot Cancel', 'Cannot cancel a leave request that has been approved');
      return;
    }
    
    this.pendingCancelId = requestId;
    this.inputModalTitle = 'Cancel Leave Request';
    this.inputModalMessage = 'Please enter cancellation reason:';
    this.showInputModal = true;
  }

  onCancelConfirmed(reason: string): void {
    if (!this.pendingCancelId) return;

    this.loadingService.show();
    this.selfServiceService.cancelLeaveRequest(this.pendingCancelId, reason)
      .subscribe({
        next: () => {
          this.loadingService.hide();
          this.toast.success('Request Cancelled', 'Your leave request has been cancelled successfully.');
          this.loadLeaveRequests();
          this.loadLeaveBalance();
          this.closeInputModal();
        },
        error: (error) => {
          console.error('Error cancelling request:', error);
          this.loadingService.hide();
          this.toast.error('Cancellation Failed', error.error?.message || 'Failed to cancel leave request.');
          this.closeInputModal();
        }
      });
  }

  closeInputModal(): void {
    this.showInputModal = false;
    this.pendingCancelId = null;
  }

  getStatusClass(status: string): string {
    const statusMap: { [key: string]: string } = {
      'Pending': 'status-pending',
      'Approved': 'status-approved',
      'Rejected': 'status-rejected',
      'Cancelled': 'status-cancelled'
    };
    return statusMap[status] || '';
  }

  getStatusIcon(status: string): string {
    const iconMap: { [key: string]: string } = {
      'Pending': 'bi-clock-fill',
      'Approved': 'bi-check-circle-fill',
      'Rejected': 'bi-x-circle-fill',
      'Cancelled': 'bi-slash-circle-fill'
    };
    return iconMap[status] || 'bi-question-circle-fill';
  }

  getBalancePercentage(balance: any): number {
    if (balance.totalDays === 0) return 0;
    return (balance.balanceDays / balance.totalDays) * 100;
  }

  getBalanceColor(percentage: number): string {
    if (percentage >= 70) return '#10b981'; // Green
    if (percentage >= 40) return '#f59e0b'; // Orange
    return '#ef4444'; // Red
  }

  // ── MC letter / supporting document ─────────────────────

  /** True when the chosen leave type in the new-request form is medical leave. */
  get isMedicalSelected(): boolean {
    const t = this.leaveTypes.find(x => x.id == this.newLeaveRequest.leaveTypeId);
    return t?.code === MEDICAL_CODE;
  }

  isMedical(request: LeaveRequest): boolean { return request.leaveTypeCode === MEDICAL_CODE; }

  docLabel(request: LeaveRequest): string { return this.isMedical(request) ? 'MC letter' : 'Supporting document'; }

  canAddDocument(request: LeaveRequest): boolean {
    return request.status === 'Pending' || request.status === 'Approved';
  }

  onNewRequestFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    if (file) {
      const err = LeaveAttachmentService.validate(file);
      if (err) { this.toast.warning('Document', err); input.value = ''; this.newRequestFile = null; return; }
    }
    this.newRequestFile = file;
  }

  onRequestFile(request: LeaveRequest, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const err = LeaveAttachmentService.validate(file);
    if (err) { this.toast.warning('Document', err); return; }
    this.uploadDocument(request.id, file);
  }

  private uploadDocument(leaveRequestId: number, file: File): void {
    this.uploadingId = leaveRequestId;
    this.attachments.upload(leaveRequestId, file).subscribe({
      next: () => {
        this.uploadingId = null;
        this.toast.success('Document Uploaded', file.name + ' was added to your leave request. HR has been notified.');
        this.loadLeaveRequests();
      },
      error: (e) => {
        this.uploadingId = null;
        this.toast.error('Upload Failed', e?.error?.message || 'Could not upload the document.');
      }
    });
  }

  viewDocument(request: LeaveRequest): void {
    this.attachments.open(request.id, (msg) => this.toast.error('Document', msg));
  }

  canCancelRequest(status: string): boolean {
    return status !== 'Approved' && status !== 'Cancelled';
  }

  backToHome(): void {
    this.router.navigate(['/home']);
  }
}
