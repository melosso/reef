<script lang="ts">
  import { Paperclip } from '@lucide/svelte';
  import { formatBytes } from '../lib/format';
  import type { ApprovalAction } from '../models/ApprovalAction';
  import type { ApprovalAttachment } from '../models/ApprovalAttachment';
  import type { AttachmentConfig } from '../models/AttachmentConfig';
  import type { EmailPreview } from '../models/EmailPreview';

  let { preview, onact }: { preview: EmailPreview; onact: (kind: ApprovalAction) => void } = $props();

  const redacted = (v: string | null | undefined) => v === '[REDACTED]';

  const files = $derived.by((): ApprovalAttachment[] => {
    const config = preview.attachmentConfig;
    if (!config || config === 'null') return [];
    try {
      const c: AttachmentConfig = JSON.parse(config);
      return c.attachments || c.generatedAttachments || c.GeneratedAttachments || [];
    } catch {
      return [];
    }
  });
</script>

<article class="preview">
  <header>
    <h2>{redacted(preview.subject) ? 'Redacted' : preview.subject || 'No subject'}</h2>
    {#if preview.status === 'Pending'}
      <div class="actions">
        <button type="button" class="btn danger" onclick={() => onact('reject')}>Reject</button>
        <button type="button" class="btn" onclick={() => onact('skip')}>Skip</button>
        <button type="button" class="btn primary" onclick={() => onact('approve')}>Approve and send</button>
      </div>
    {/if}
  </header>
  <dl class="meta">
    <dt>To</dt>
    <dd>{redacted(preview.recipients) ? 'Redacted' : preview.recipients}</dd>
    {#if preview.ccAddresses}
      <dt>Cc</dt>
      <dd>{redacted(preview.ccAddresses) ? 'Redacted' : preview.ccAddresses}</dd>
    {/if}
    {#if files.length}
      <dt>Files</dt>
      <dd>
        <ul class="files">
          {#each files as att, i (i)}
            {const size = $derived(
              att.fileSize || att.FileSize || Math.floor(((att.contentBase64 || att.ContentBase64 || '').length * 3) / 4),
            )}
            <li>
              <Paperclip size={13} />{att.fileName || att.filename || att.Filename || `Attachment ${i + 1}`}
              <span class="muted">{formatBytes(size)}</span>
            </li>
          {/each}
        </ul>
      </dd>
    {/if}
  </dl>
  {#if redacted(preview.htmlBody)}
    <p class="muted">Content redacted</p>
  {:else}
    <iframe class="frame" sandbox="" title="Email body" srcdoc={preview.htmlBody}></iframe>
  {/if}
</article>

<style>
  .preview {
    display: flex;
    flex-direction: column;
    gap: 16px;
    height: 100%;
    min-height: 0;
    padding: 24px 32px;
  }
  header {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-start;
    gap: 12px 16px;
  }
  h2 {
    flex: 1 1 280px;
    min-width: 0;
    font-size: 18px;
    font-weight: 600;
    word-break: break-word;
  }
  .actions {
    display: flex;
    gap: 8px;
    flex: none;
  }
  .meta {
    display: grid;
    grid-template-columns: 48px minmax(0, 1fr);
    gap: 6px 12px;
    margin: 0;
  }
  .meta dt {
    color: var(--muted);
  }
  .meta dd {
    margin: 0;
    word-break: break-word;
  }
  .files {
    list-style: none;
    padding: 0;
    margin: 0;
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .files li {
    display: flex;
    align-items: center;
    gap: 8px;
  }
  .frame {
    flex: 1;
    width: 100%;
    min-height: 320px;
    border: 1px solid var(--line);
    border-radius: var(--radius);
    background: #ffffff;
  }
</style>
