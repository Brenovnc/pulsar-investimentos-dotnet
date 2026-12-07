import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MarketService } from '../core/market.service';
import { Icon } from '../shared/icon';

/**
 * State of the real-time link, in the header. Shape and text, not just color; on narrow screens the text stays for
 * screen readers only. Retries are automatic, so there is nothing to click.
 */
@Component({
  selector: 'app-link-status',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  template: `
    <div class="flex h-10 items-center gap-2 text-xs font-semibold whitespace-nowrap" role="status">
      @switch (market.state()) {
        @case ('connected') {
          <span class="size-2.5 animate-pulse-dot rounded-full bg-signal" aria-hidden="true"></span>
          <span class="text-white/90 max-sm:sr-only">Ao vivo</span>
        }
        @case ('reconnecting') {
          <app-icon name="refresh" [size]="16" class="animate-spin text-warn-line" />
          <span class="text-warn-line max-sm:sr-only">Reconectando…</span>
        }
        @default {
          <span class="size-2.5 rounded-full border border-white/60" aria-hidden="true"></span>
          <span class="text-white/70 max-sm:sr-only">Conectando…</span>
        }
      }
    </div>
  `,
})
export class LinkStatus {
  protected readonly market = inject(MarketService);
}
