<template>
<svg viewBox="0 0 960 260" preserveAspectRatio="xMaxYMid slice" aria-hidden="true" class="art">
 <defs>
  <radialGradient id="nebula" cx="77%" cy="80%" r="75%"><stop stop-color="#5863a6"/><stop offset=".5" stop-color="#2f416e"/><stop offset="1" stop-color="#19243e"/></radialGradient>
  <linearGradient id="nightFog"><stop stop-color="#19243e"/><stop offset=".55" stop-color="#19243e" stop-opacity="0"/></linearGradient>
 </defs>
 <path d="M0 0H960V260H0Z" fill="url(#nebula)"/>
 <g fill="#fcfbff"><circle v-for="n in 140" :key="n" :cx="(n*n*47)%960" :cy="(n*73)%251" :r="n%4===0?1.2:.6" :opacity=".28+n%6*.1"/></g>
 <g transform="translate(723 130) rotate(-19)" stroke="#adbeff" fill="none">
  <ellipse v-for="n in 5" :key="n" :rx="70+n*45" :ry="17+19*n" :opacity=".6-n*.08"/>
  <circle r="61" stroke-dasharray="1 6"/>
  <g class="orbit"><path d="M-106-48-60-65-33-106 55-73 97-103 139-56" opacity=".7"/>
    <g fill="white"><circle cx="-106" cy="-48" r="2"/><circle cx="-60" cy="-65" r="3.5"/><circle cx="-33" cy="-106" r="2.5"/><circle cx="55" cy="-73" r="4"/><circle cx="97" cy="-103" r="2"/><circle cx="139" cy="-56" r="3"/></g>
  </g>
  <circle r="40" fill="#ffeed5" stroke="none"/><path d="M-32-27Q2 12 38-13Q20 63-27 28Q-53 0-32-27" fill="#dccac4" opacity=".5" stroke="none"/>
  <path d="M-115 0a115 36 0 1 0 230 0" stroke="#fff3e0" stroke-width="2"/>
  <circle cx="-94" cy="21" r="5" fill="#c6d4ff"/>
 </g>
 <path d="M0 259 401 205 489 211 563 187 702 227 788 203 810 210 960 148V260" fill="#223052"/>
 <path d="M0 260 462 209 649 241 801 226 845 212 879 220 960 192V260" fill="#131e38"/>
 <path d="M0 0H960V260H0Z" fill="url(#nightFog)"/>
</svg>
</template>
<style scoped>.orbit{animation:arc 20s ease-in-out infinite alternate}@keyframes arc{to{transform:rotate(15deg)}} </style>
