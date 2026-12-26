<template>
<svg viewBox="0 0 960 260" preserveAspectRatio="xMaxYMid slice" aria-hidden="true" class="art">
  <defs>
    <linearGradient id="sky"><stop stop-color="#e3f3ed"/><stop offset=".55" stop-color="#d4ede5"/><stop offset="1" stop-color="#a7d5d0"/></linearGradient>
    <linearGradient id="ridge" x2="0" y2="1"><stop stop-color="#589897"/><stop offset="1" stop-color="#a9d6ca"/></linearGradient>
    <linearGradient id="lake" x2="0" y2="1"><stop stop-color="#c1e4d6"/><stop offset="1" stop-color="#75b7ae"/></linearGradient>
    <linearGradient id="fog"><stop stop-color="#e2f3ed"/><stop offset=".25" stop-color="#e2f3ed" stop-opacity=".97"/><stop offset=".6" stop-color="#e2f3ed" stop-opacity="0"/></linearGradient>
    <g id="pine" fill="currentColor"><path d="M-1 0v-43h2V0M0-55L-8-32l5-1-9 15 7-1-11 15H15L5-20l6 2-8-15 5 1Z"/></g>
  </defs>
  <path fill="url(#sky)" d="M0 0H960V260H0Z"/>
  <circle cx="694" cy="88" r="73" fill="#fff4c6" opacity=".18"/>
  <circle cx="694" cy="88" r="42" fill="#fff6d7"/>
  <g fill="none" stroke="#ffffff" stroke-linecap="round" opacity=".5">
    <path d="M452 57h160m-94-5h42m192 18h85m-53-7h91M579 95h160m-236 6h136"/>
  </g>
  <path fill="#8fc1ba" d="M245 148 388 82 426 94 450 86 523 119 558 111 603 126 638 110 650 114 688 99 720 115 789 81 811 89 871 52 917 79 960 47V180H245Z"/>
  <path fill="url(#ridge)" d="M270 155 366 125 400 83 429 68 446 79 468 80 514 115 561 136 581 133 631 153 685 130 706 136 751 107 774 115 847 73 881 86 960 40V183H270Z"/>
  <path fill="#448783" opacity=".75" d="M240 152Q373 99 488 146T679 161Q757 151 800 119T987 71V180H240"/>
  <path fill="url(#lake)" d="M0 173H960V260H0Z"/>
  <g stroke="#fffae0" opacity=".68" stroke-linecap="round">
    <path d="M459 176h286m-72 7h70m-85 6h42m-49 7h83m-53 6h46m-85 16h46m22 0h55M407 204h159m-88 17h110m153 16h64m-247 11h75"/>
    <path d="M672 178h51m-37 21h27m-44 10h36" stroke-width="3"/>
  </g>
  <path fill="#357a72" d="M960 94Q913 108 888 143L810 167 776 178H960Z"/>
  <g color="#357a72"><use v-for="i in 21" :key="i" href="#pine" :transform="'translate('+(814+i*7)+' '+(171-i*3)+') scale('+(0.28+(i%5)*.1)+')'"/></g>
  <path d="M975 164C891 179 870 220 796 231Q688 247 679 260H975" fill="#1e5d59"/>
  <g color="#1e5d59"><use v-for="i in 26" :key="i" href="#pine" :transform="'translate('+(766+i*8)+' '+(246-i*2.4)+') scale('+(0.23+(i%6)*.09+i*.016)+')'"/></g>
  <g color="#164c47"><use href="#pine" transform="translate(925 222) scale(2.3)"/><use href="#pine" transform="translate(961 216) scale(3.2)"/><use href="#pine" transform="translate(884 239) scale(1.6)"/></g>
  <g fill="#264d4a"><path d="M592 207q22 4 48 0l-10 6h-28z"/><path d="M618 205v-32h-1v32z"/><path d="M619 174v30l16 1Z" fill="#fff6df"/><path d="M614 184v19h-12z" fill="#fff2d4"/></g>
  <g class="flock" fill="none" stroke="#36665f" stroke-width="1.8" stroke-linecap="round">
    <path d="M540 63q8-1 13 5 4-8 12-9m-61-16q7 0 10 5 3-6 10-7m54 0q6 0 9 4 2-6 8-7"/>
  </g>
  <path d="M0 0H960V260H0Z" fill="url(#fog)"/>
</svg>
</template>
<style scoped>
.flock{animation:drift 16s ease-in-out infinite alternate}
@keyframes drift{to{transform:translate(47px,10px)}}
</style>
