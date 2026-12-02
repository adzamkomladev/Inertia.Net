import { createInertiaApp } from '@inertiajs/vue3'
//#if (live == "sse")
import { sse } from './lib/inertia-sse'
//#elseif (live == "signalr")
import { signalr } from './lib/inertia-signalr'
//#else
// Live props over SignalR: uncomment, then call AddInertiaLive().AddSignalR() and MapInertiaLiveHub() in Program.cs.
// import { signalr } from './lib/inertia-signalr'
//#endif

// @inertiajs/vite injects the page resolver (ClientApp/pages/**) and the Vue app setup.
createInertiaApp({
  serverHead: true, // head tags set on the server with Render(...).WithHead(...)
  //#if (live == "sse")
  live: sse(), // Server-Sent Events from MapInertiaLiveSse() in Program.cs
  ////#elseif (live == "signalr")
  //// The SignalR hub from MapInertiaLiveHub() in Program.cs.
  //live: signalr(),
  //#else
  // live: signalr(),
  //#endif
})
