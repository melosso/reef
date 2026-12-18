export interface ApprovalRequest {
  title: string;
  message?: string | null;
  approveLabel: string;
  rejectLabel: string;
  allowReject: boolean;
  hideRows: boolean;
  approverRoles: string[];
}
