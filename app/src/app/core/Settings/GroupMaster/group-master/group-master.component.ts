import { ChangeDetectorRef, Component, OnInit, ViewChild, AfterViewInit, ElementRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatIconModule } from '@angular/material/icon';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import { MatPaginator, MatPaginatorModule } from '@angular/material/paginator';
import { MatSort, MatSortModule } from '@angular/material/sort';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { GroupsService } from '../../../../profile/groups.service';
import { PostsService } from '../../../../profile/posts.service';
import { FeedPerson, Group } from '../../../../profile/post.model';
import { HelpButtonComponent } from '../../../../shared/help-button/help-button.component';
import { GROUP_MASTER_HELP } from '../../../../shared/page-help/master-help.content';

@Component({
  selector: 'app-group-master',
  standalone: true,
  imports: [
    HelpButtonComponent,
    CommonModule,
    FormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatTableModule,
    MatPaginatorModule,
    MatSortModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    MatSelectModule
  ],
  templateUrl: './group-master.component.html',
  styleUrl: './group-master.component.css'
})
export class GroupMasterComponent implements OnInit, AfterViewInit {
  /** The text of the Help button. */
  readonly help = GROUP_MASTER_HELP;

  @ViewChild(MatPaginator) paginator!: MatPaginator;
  @ViewChild(MatSort) sort!: MatSort;

  /** Puts the cursor in the name field as soon as the New Group panel opens. */
  @ViewChild('newGroupNameInput') set newGroupNameInput(ref: ElementRef<HTMLInputElement> | undefined) {
    ref?.nativeElement.focus();
  }

  /** Write access to Group Master. Without it the page only shows the groups. */
  canEdit = false;
  displayedColumns: string[] = ['id', 'name', 'description', 'members'];

  /** People with access to the selected property: the only people who can be put in its groups. */
  people: FeedPerson[] = [];
  /** The ticked members per group, kept as stable arrays so the open list isn't reset on every change detection. */
  memberSelections: { [groupId: number]: number[] } = {};
  savingMembersFor: number | null = null;
  membersError: string | null = null;
  dataSource = new MatTableDataSource<Group>([]);

  isLoading = false;

  showNewGroupForm = false;
  newGroupName = '';
  newGroupDescription = '';

  editingGroupId: number | null = null;
  editGroupName = '';
  editGroupDescription = '';

  // The app is zoneless: state set in HTTP callbacks must mark the view for check to be shown
  constructor(private groupsService: GroupsService, private postsService: PostsService, private cdr: ChangeDetectorRef) {}

  ngOnInit(): void {
    this.groupsService.groups$.subscribe(groups => {
      this.dataSource.data = groups;
      this.memberSelections = Object.fromEntries(groups.map(g => [g.id, g.members.map(m => m.id)]));
      this.cdr.markForCheck();
    });
    this.groupsService.refresh();
    this.groupsService.canEdit().subscribe(canEdit => {
      this.canEdit = canEdit;
      this.displayedColumns = ['id', 'name', 'description', 'members', ...(canEdit ? ['actions'] : [])];
      this.cdr.markForCheck();
    });
    this.postsService.getPeople().subscribe(people => {
      this.people = people;
      this.cdr.markForCheck();
    });
  }

  ngAfterViewInit(): void {
    this.dataSource.paginator = this.paginator;
    this.dataSource.sort = this.sort;
  }

  applyFilter(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.dataSource.filter = value.trim().toLowerCase();
  }

  toggleNewGroupForm(): void {
    if (this.showNewGroupForm) {
      this.closeNewGroupForm();
    } else {
      this.showNewGroupForm = true;
    }
  }

  closeNewGroupForm(): void {
    this.showNewGroupForm = false;
    this.newGroupName = '';
    this.newGroupDescription = '';
  }

  /** True when the typed name matches an existing group (a hint only; it does not block saving). */
  get isDuplicateNewGroupName(): boolean {
    const name = this.newGroupName.trim().toLowerCase();
    return !!name && this.dataSource.data.some(g => g.name.trim().toLowerCase() === name);
  }

  createGroup(): void {
    if (!this.newGroupName.trim()) {
      return;
    }

    this.isLoading = true;
    this.groupsService.addGroup(this.newGroupName, this.newGroupDescription).subscribe(() => {
      this.newGroupName = '';
      this.newGroupDescription = '';
      this.showNewGroupForm = false;
      this.isLoading = false;
    });
  }

  startEditGroup(group: Group): void {
    this.editingGroupId = group.id;
    this.editGroupName = group.name;
    this.editGroupDescription = group.description;
  }

  cancelEditGroup(): void {
    this.editingGroupId = null;
    this.editGroupName = '';
    this.editGroupDescription = '';
  }

  saveEditGroup(): void {
    if (this.editingGroupId == null || !this.editGroupName.trim()) {
      return;
    }

    this.isLoading = true;
    this.groupsService.updateGroup(this.editingGroupId, this.editGroupName, this.editGroupDescription).subscribe(() => {
      this.cancelEditGroup();
      this.isLoading = false;
    });
  }

  memberNames(group: Group): string {
    return group.members.map(m => m.userName).join(', ');
  }

  /** Saves the ticked members when the list closes (one request, not one per tick). */
  saveMembers(group: Group): void {
    const userIds = this.memberSelections[group.id] ?? [];
    const before = group.members.map(m => m.id).sort().join(',');
    if (before === userIds.slice().sort().join(',')) {
      return;
    }

    this.savingMembersFor = group.id;
    this.membersError = null;
    this.groupsService.setMembers(group.id, userIds).subscribe(ok => {
      this.savingMembersFor = null;
      if (!ok) {
        this.membersError = `The members of "${group.name}" could not be saved.`;
      }
      this.cdr.markForCheck();
    });
  }

  deleteGroup(group: Group): void {
    if (!confirm(`Delete group "${group.name}"?`)) {
      return;
    }

    this.isLoading = true;
    this.groupsService.deleteGroup(group.id).subscribe(() => {
      if (this.editingGroupId === group.id) {
        this.cancelEditGroup();
      }
      this.isLoading = false;
    });
  }
}
