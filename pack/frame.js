import { hideOnFullscreen, initTheme, option, zebar } from './common.js';

initTheme();
hideOnFullscreen();
zebar.currentWidget().tauriWindow.setIgnoreCursorEvents(true)
  .catch(error => console.error('[stellaria] Frame click-through', error));

option('frame', true, on => {
  const window_ = zebar.currentWidget().tauriWindow;
  (on === false ? window_.hide() : window_.show()).catch(error => console.error('[stellaria] Frame', error));
});
