/** Built-in resource view v1. All approvals remain in the host. */
export interface ResourceContext {
  readonly root: string | null
  call<T>(operation:string, args?:Record<string,unknown>):Promise<T>
  chooseRoot():Promise<void>
}
export interface ResourceView {
  mount(element:HTMLElement, context:ResourceContext):()=>void
}
