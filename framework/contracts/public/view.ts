export type JsonValue = string | number | boolean | null | JsonValue[] | { [field:string]: JsonValue }

/** Built-in, trusted views only. Arguments are checked again at the host boundary. */
export interface ModuleContext {
  readonly preview: boolean
  readonly edition: string
  call(tool: string, args: Record<string, JsonValue>): Promise<unknown>
  manage(): void
}

export interface MountedView {
  refresh(context?: ModuleContext): Promise<void>
  dispose(): void
}

export interface ModuleView {
  mount(element: HTMLElement, context: ModuleContext): MountedView
}
