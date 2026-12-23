import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { BehaviorSubject, Observable, tap } from 'rxjs';
import { LoginRequest, LoginResponse } from '../models/auth.model';
import { environment } from '../../../environments/environment';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly TOKEN_KEY = 'hrms_token';
  private readonly USER_KEY  = 'hrms_user';
  private isBrowser = typeof window !== 'undefined';
  private loggedIn$ = new BehaviorSubject<boolean>(this.hasToken());

  constructor(private http: HttpClient, private router: Router) {}

  login(payload: LoginRequest): Observable<LoginResponse> {
    const url = `${environment.apiUrl}/auth/login`;
    return this.http.post<LoginResponse>(url, payload).pipe(
      tap(res => {
        const userData = {
          username:          res.username,
          role:              res.role,
          employeeId:        res.employeeId,
          mustChangePassword: res.mustChangePassword ?? false
        };
        this.setItem(this.TOKEN_KEY, res.token);
        this.setItem(this.USER_KEY, JSON.stringify(userData));
        this.loggedIn$.next(true);
      })
    );
  }

  /** Super Admin portal login (admin.marshrms.com). Same session storage, role "SuperAdmin". */
  loginPlatform(payload: LoginRequest): Observable<LoginResponse> {
    return this.http.post<LoginResponse>(`${environment.apiUrl}/platform/auth/login`, payload).pipe(
      tap(res => {
        this.setItem(this.TOKEN_KEY, res.token);
        this.setItem(this.USER_KEY, JSON.stringify({ username: res.username, role: res.role }));
        this.loggedIn$.next(true);
      })
    );
  }

  mustChangePassword(): boolean {
    const user = this.getUser() as any;
    return user?.mustChangePassword === true;
  }

  clearMustChangePassword(): void {
    const raw = this.getItem(this.USER_KEY);
    if (!raw) return;
    const user = JSON.parse(raw);
    user.mustChangePassword = false;
    this.setItem(this.USER_KEY, JSON.stringify(user));
  }

  logout(): void {
    // Ends this browser's login on the server too; the user's other browsers and phones stay signed in
    if (this.getToken() && this.getUser()?.role !== 'SuperAdmin')
      this.http.post(`${environment.apiUrl}/auth/logout`, {}).subscribe({ error: () => { /* signed out here anyway */ } });
    this.clearSession();
    this.router.navigate(['/login']);
  }

  clearSession(): void {
    this.removeItem(this.TOKEN_KEY);
    this.removeItem(this.USER_KEY);
    this.loggedIn$.next(false);
  }

  getToken(): string | null {
    return this.getItem(this.TOKEN_KEY);
  }

  getUser(): { username: string; role: string; employeeId?: number } | null {
    const raw = this.getItem(this.USER_KEY);
    return raw ? JSON.parse(raw) : null;
  }

  isLoggedIn(): Observable<boolean> {
    return this.loggedIn$.asObservable();
  }

  isAuthenticated(): boolean {
    return this.hasToken();
  }

  isAdmin(): boolean {
    const user = this.getUser();
    return user?.role?.toLowerCase() === 'admin';
  }

  isUser(): boolean {
    const user = this.getUser();
    return user?.role?.toLowerCase() === 'user';
  }

  getUsername(): string | null {
    const user = this.getUser();
    return user?.username ?? null;
  }

  getRole(): string | null {
    const user = this.getUser();
    return user?.role ?? null;
  }

  getEmployeeId(): number | null {
    const user = this.getUser();
    return user?.employeeId ?? null;
  }

  private hasToken(): boolean {
    return !!this.getItem(this.TOKEN_KEY);
  }

  private getItem(key: string): string | null {
    return this.isBrowser ? localStorage.getItem(key) : null;
  }

  private setItem(key: string, value: string): void {
    if (this.isBrowser) localStorage.setItem(key, value);
  }

  private removeItem(key: string): void {
    if (this.isBrowser) localStorage.removeItem(key);
  }
}
