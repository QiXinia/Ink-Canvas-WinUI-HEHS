import { taskpool } from '@kit.ArkTS';
import { computeSmartScriptRequest } from '@inkcanvas/core';

@Concurrent
function computeLayout(request: ArrayBuffer): ArrayBuffer | null {
  return computeSmartScriptRequest(request, () => taskpool.Task.isCanceled());
}

export class SmartScriptTask {
  private active: taskpool.Task | null = null;

  async run(request: ArrayBuffer): Promise<ArrayBuffer | null> {
    this.cancel();
    const task = new taskpool.Task(computeLayout, request);
    task.setTransferList([request]);
    this.active = task;
    try { return await taskpool.execute(task, taskpool.Priority.MEDIUM) as ArrayBuffer | null; }
    finally { if (this.active === task) this.active = null; }
  }

  cancel(): void {
    const task = this.active;
    this.active = null;
    if (task !== null) {
      try { taskpool.cancel(task); } catch {}
    }
  }
}
