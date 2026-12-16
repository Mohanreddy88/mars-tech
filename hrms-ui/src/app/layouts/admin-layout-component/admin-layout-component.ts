import { Component, DestroyRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter } from 'rxjs';
import { NavigationEnd, Router, RouterOutlet, RouterLink } from '@angular/router';
import { areaFor } from '../../core/theme-area';
import { SidebarComponent } from '../../shared/components/sidebar-component/sidebar-component';
import { NavbarComponent } from '../../shared/components/navbar-component/navbar-component';
import { ToastComponent } from '../../shared/components/toast-component/toast-component';
import { AssistantWidgetComponent } from '../../shared/components/assistant-widget/assistant-widget.component';

@Component({
  selector: 'app-admin-layout-component',
  standalone: true,
  imports: [RouterOutlet, RouterLink, SidebarComponent, NavbarComponent, ToastComponent, AssistantWidgetComponent],
  templateUrl: './admin-layout-component.html',
  styleUrl: './admin-layout-component.scss'
})
export class AdminLayoutComponent {
  mobileMenuOpen = false;
  /** Footer copyright year (current year, so it never goes stale). */
  readonly year = new Date().getFullYear();
  /** The part of the app the page belongs to (fees, exams, …): its colour and icon come from theme.scss. */
  area = 'home';

  constructor() {
    const router = inject(Router);
    this.area = areaFor(router.url);
    router.events.pipe(filter(e => e instanceof NavigationEnd), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(e => this.area = areaFor((e as NavigationEnd).urlAfterRedirects));
  }

  onMobileMenuToggle(isOpen: boolean): void {
    this.mobileMenuOpen = isOpen;
  }
}
