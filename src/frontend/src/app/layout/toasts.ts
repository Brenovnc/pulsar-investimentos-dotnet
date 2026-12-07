import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ToastService } from '../core/toast.service';
import { Icon } from '../shared/icon';

@Component({
  selector: 'app-toasts',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    <div class="pointer-events-none fixed inset-x-0 bottom-0 z-40 flex flex-col items-center gap-2 p-4 sm:items-end"
      role="status" aria-live="polite">
      @for (t of toasts.toasts(); track t.id) {
        <div class="pointer-events-auto flex w-full max-w-sm items-start gap-3 rounded-xl border px-4 py-3 text-sm shadow-lg"
          [class]="t.kind === 'error' ? 'border-down/40 bg-down-soft text-down' : 'border-night-2 bg-night text-white'">
          <app-icon [name]="t.kind === 'error' ? 'warning' : t.kind === 'info' ? 'info' : 'check'" class="mt-0.5"
            [class.text-signal]="t.kind !== 'error'" />
          <p class="flex-1 font-medium">{{ t.text }}</p>
          <button type="button" class="-m-1 rounded p-1 opacity-80 hover:opacity-100" (click)="toasts.dismiss(t.id)"
            [class.on-dark]="t.kind !== 'error'">
            <app-icon name="x" [size]="16" /><span class="sr-only">Fechar aviso</span>
          </button>
        </div>
      }
    </div>
  `,
})
export class Toasts {
  protected readonly toasts = inject(ToastService);
}
