import { Component, OnInit, ChangeDetectorRef } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { environment } from '../../../environments/environment';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { ACTIVATE_ACCOUNT_HELP } from '../../../shared/page-help/auth-help.content';

@Component({
  selector: 'app-activate-account',
  standalone: true,
  imports: [HelpButtonComponent, FormsModule, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule, MatProgressSpinnerModule],
  templateUrl: './activate-account.html',
  styleUrls: ['../auth-page.css', './activate-account.css']
})
export class ActivateAccountComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = ACTIVATE_ACCOUNT_HELP;

  loading = true;
  success = false;
  message = '';
  userId: string | null = null;
  token: string | null = null;
  showResendForm = false;
  resendEmail = '';
  resendLoading = false;
  /** A new link was asked for, so the page no longer says that activation failed. */
  resendSent = false;

  constructor(
    private route: ActivatedRoute,
    private router: Router,
    private http: HttpClient,
    private cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    // Extract query parameters
    this.userId = this.route.snapshot.queryParamMap.get('userId');
    this.token = this.route.snapshot.queryParamMap.get('token');

    if (!this.userId || !this.token) {
      this.loading = false;
      this.success = false;
      this.message = 'Invalid activation link. Please check your email and try again.';
      return;
    }

    // Call backend API to activate account
    this.activateAccount();
  }

  private activateAccount(): void {
    // Token is already URL-safe (+ → -, / → _, = stripped during encoding).
    // Do NOT encodeURIComponent — that would double-encode and break decoding on the server.
    const apiUrl = `${environment.apiUrl}/account/ConfirmEmail?userId=${this.userId}&token=${this.token}`;

    this.http.post<any>(apiUrl, {}).subscribe({
      next: (response) => {
        this.loading = false;
        this.success = true;
        this.message = response.message || 'Your account has been activated successfully!';
        this.cdr.detectChanges(); // Explicitly trigger change detection
      },
      error: (error: HttpErrorResponse) => {
        console.error('❌ Activation error:', error);
        this.loading = false;
        this.success = false;

        if (error.error && error.error.message) {
          this.message = error.error.message;
        } else if (error.status === 400) {
          this.message = 'Invalid or expired activation link.';
        } else if (error.status === 404) {
          this.message = 'Account not found.';
        } else {
          this.message = 'Activation failed. Please try again or contact support.';
        }
        this.cdr.detectChanges(); // Explicitly trigger change detection
      }
    });
  }

  goToLogin(): void {
    this.router.navigate(['/']);
  }

  goToSignup(): void {
    this.router.navigate(['/create-user']);
  }

  resendActivation(): void {
    this.showResendForm = true;
  }

  cancelResend(): void {
    this.showResendForm = false;
    this.resendEmail = '';
  }

  submitResendEmail(): void {
    if (!this.resendEmail || !this.validateEmail(this.resendEmail)) {
      alert('Please enter a valid email address');
      return;
    }

    this.resendLoading = true;
    const apiUrl = `${environment.apiUrl}/account/ResendActivationEmail`;

    this.http.post<any>(apiUrl, { email: this.resendEmail }).subscribe({
      next: (response) => {
        this.resendLoading = false;
        this.showResendForm = false;
        this.resendSent = true;
        this.message = response.message || 'Activation email sent! Please check your inbox.';
        this.resendEmail = '';
        this.cdr.markForCheck();
      },
      error: (error: HttpErrorResponse) => {
        this.resendLoading = false;
        this.cdr.markForCheck();

        if (error.error && error.error.message) {
          alert(error.error.message);
        } else {
          alert('Failed to send activation email. Please try again.');
        }
      }
    });
  }

  private validateEmail(email: string): boolean {
    const emailRegex = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
    return emailRegex.test(email);
  }
}
