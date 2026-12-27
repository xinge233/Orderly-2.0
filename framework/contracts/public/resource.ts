/** Built-in resource view v1. All approvals remain in the host. */
export interface ResourceContext {
  readonly root: string | null
  call<T>(operation:string, args?:Record<string,unknown>):Promise<T>
  chooseRoot():Promise<void>
}
export interface SummaryCard {
  count:number
  empty:string
  lines:{label:string;detail:string}[]
}
/**
 * A trusted view shipped with a module. The variant is also its asset folder
 * (`extensions/<module>/<variant>/view.js` + `view.css`) and the suffix of the
 * theme id exposed to appearance profiles (`<module>-<variant>`). `default`
 * is required; every other unique variant is optional and selected manually
 * unless it declares `match`.
 */
export interface ViewManifest {
  variant:string
  title:string
  /** Global theme id that selects this view automatically when unambiguous. */
  match?:string
  /** Optional six digit accent, checked again when rendered. */
  accent?:string
  /** Optional radius in 0..28. */
  radius?:number
}
export interface ControllerManifest {
  id:string; version:string; viewApi:number; tools:number[]; operations:string[]
  defaultTitle:string; alternateTitle?:string; summary:string; action:string; event?:string; adaptTo?:string
  /**
   * Dynamic view catalog. When omitted the controller is treated as the legacy
   * two-entry declaration: `default` plus `alternate` if alternateTitle exists.
   * When present, `default` must be included; any number of extra variants is
   * allowed. Titles are display-only; ids never grant permissions.
   */
  views?:ViewManifest[]
}
export interface Controller<T> {
  manifest:ControllerManifest
  bindings(context:ResourceContext):T
  summary?(context:ResourceContext):Promise<SummaryCard>
  quick?(model:T):void
  refresh?(model:T):Promise<void>
  /**
   * Optional release guard evaluated with the mounted model. Returning true
   * must mean the view holds no unsaved edits and no operation in flight.
   * Anything except the literal `true` is treated as unsafe.
   */
  canRelease?(model:T):boolean
}
