import { Routes } from '@angular/router';
import { PropertyLandingComponent } from './property-landing.component';
import { ReportsComponent } from '../../Menu/reports/reports.component';
import { MenuAccessMap } from '../../core/Settings/MenuAccessMap/menu-access-map/menu-access-map';
import { PropertyMasterComponent } from '../property-master/property-master.component';
import { GroupMasterComponent } from '../../core/Settings/GroupMaster/group-master/group-master.component';
import { Dashboard1Component } from '../../dashboard/dashboard1/dashboard1.component';
import { noGuestGuard } from '../../core/auth/guards/no-guest.guard';
import { reportAccessGuard } from '../../core/auth/guards/report-access.guard';
import { ProfileComponent } from '../../profile/profile.component';

export const PROPERTY_LANDING_ROUTES: Routes = [
  {
    path: '',
    component: PropertyLandingComponent,
    children: [
      // Default route - redirect to dashboard1
      { path: '', redirectTo: 'dashboard1', pathMatch: 'full' },

      // Dashboard - Home page (guests can view)
      { path: 'dashboard1', component: Dashboard1Component },

      // Report screen shown when user clicks the "Bookings report" menu item (guests can view)
      { path: 'bookingsReport', component: ReportsComponent },

      // Revenue, occupancy, arrivals & departures, outstanding payments, cancellations (one screen, keyed by report).
      // Each report is its own menu, so it opens only for users who have that menu in their Menu Access Mapping.
      {
        path: 'reports/:reportKey',
        canActivate: [reportAccessGuard],
        loadComponent: () => import('../../Menu/reports/report-view/report-view.component').then(m => m.ReportViewComponent),
      },

      // Query Builder — the user's own questions over bookings, guests and rooms (read-only). The API decides who may use
      // it and shows a guest demo only the demo property; the screen shows a "no access" message on a 403
      {
        path: 'query-builder',
        loadComponent: () => import('../../Menu/query-builder/query-builder.component').then(m => m.QueryBuilderComponent),
      },

      // New booking entry form — nested so the persistent top nav is preserved.
      // Open to the guest demo: the API only lets it change the demo property ([DemoGuestChangesDemoPropertyOnly]).
      {
        path: 'bookingsReport/new',
        loadComponent: () => import('../../bookings/booking-entry/booking-entry.component').then(m => m.BookingEntryComponent),
      },

      // Edit & confirm a booking (e.g. complete a quick booking) — nested to keep the nav shell.
      // Open to the guest demo, limited by the API to the demo property.
      {
        path: 'bookingsReport/edit/:bookingId',
        loadComponent: () => import('../../bookings/booking-edit/booking-edit.component').then(m => m.BookingEditComponent),
      },

      // Menu access matrix — admin only, block guests
      { path: 'MenuAccessmapping', component: MenuAccessMap, canActivate: [noGuestGuard] },

      // Property Master Management — write operations, block guests
      { path: 'property-master', component: PropertyMasterComponent, canActivate: [noGuestGuard] },

      // Group Master Management — write operations, block guests
      { path: 'group-master', component: GroupMasterComponent, canActivate: [noGuestGuard] },

      // Guest Master — guest details, photo and identity documents. Open to the guest demo: the API limits it to the demo property's guests
      {
        path: 'guest-master',
        loadComponent: () => import('../../core/Settings/GuestMaster/guest-master.component').then(m => m.GuestMasterComponent),
      },

      // Rooms Master — a property's rooms (code, name, type, sleeps, nightly rate). Open to the guest demo read-only:
      // the API shows the demo property's rooms and refuses changes
      {
        path: 'rooms-master',
        loadComponent: () => import('../../core/Settings/RoomsMaster/rooms-master.component').then(m => m.RoomsMasterComponent),
      },

      // User Account Master — every login in the system. System admins only: the API refuses everyone else, and the
      // screen shows a "system admins only" message. Not for the guest demo.
      {
        path: 'user-accounts',
        loadComponent: () => import('../../core/Settings/UserAccounts/user-accounts.component').then(m => m.UserAccountsComponent),
        canActivate: [noGuestGuard],
      },

      // Admin Settings — the app's on/off switches. Master admin (today: system admins) only: the API refuses everyone
      // else, and the screen shows a "master admin only" message. Not for the guest demo.
      {
        path: 'admin-settings',
        loadComponent: () => import('../../core/Settings/AdminSettings/admin-settings.component').then(m => m.AdminSettingsComponent),
        canActivate: [noGuestGuard],
      },

      // Assistant Documents — the hotel documents the assistant answers from (upload / delete per property). The API
      // needs Property Master write access and the property in the user's own list, and refuses the guest demo
      {
        path: 'assistant-documents',
        loadComponent: () => import('../../core/Settings/AssistantDocuments/assistant-documents.component').then(m => m.AssistantDocumentsComponent),
        canActivate: [noGuestGuard],
      },

      // Access Report — everyone's activity log (who did what, when, where from, and whether it worked). System admins
      // only: the API refuses everyone else, and the screen shows a "system admins only" message. Not for the guest demo.
      {
        path: 'access-report',
        loadComponent: () => import('../../core/Settings/AccessReport/access-report.component').then(m => m.AccessReportComponent),
        canActivate: [noGuestGuard],
      },

      // User Access Report — every user and what they can do on each screen (edit, view only, hidden). System admins
      // only: the API refuses everyone else, and the screen shows a "system admins only" message. Not for the guest demo.
      {
        path: 'user-access-report',
        loadComponent: () => import('../../core/Settings/UserAccessReport/user-access-report.component').then(m => m.UserAccessReportComponent),
        canActivate: [noGuestGuard],
      },

      // Staff Master and its shared Departments / Positions lists. Open to the guest demo: the API limits it to the
      // demo property's staff and keeps the shared lists read-only
      {
        path: 'staff-master',
        loadComponent: () => import('../../core/Settings/StaffMaster/staff-master.component').then(m => m.StaffMasterComponent),
      },
      {
        path: 'staff-departments',
        loadComponent: () => import('../../core/Settings/StaffMaster/staff-list-master.component').then(m => m.StaffListMasterComponent),
        data: { kind: 'departments' },
      },
      {
        path: 'staff-positions',
        loadComponent: () => import('../../core/Settings/StaffMaster/staff-list-master.component').then(m => m.StaffListMasterComponent),
        data: { kind: 'positions' },
      },

      // My Profile — current signed-in user's info
      { path: 'profile', component: ProfileComponent },
    ],
  },
];

