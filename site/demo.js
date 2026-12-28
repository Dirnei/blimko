{
  const $ = id => document.getElementById(id);
  const files = new URL('.', document.currentScript.src); // the English page is one folder deeper

  // The visitor's own system comes first.
  const agent = navigator.userAgent, system = /Macintosh/.test(agent) ? 'mac' : /Linux/.test(agent) && !/Android/.test(agent) ? 'linux' : 'windows';
  $('downloads')?.prepend(document.querySelector(`[data-system=${system}]`));

  // Same texts as in the app, which is only in English
  const denied = 'git@github.com: Permission denied (publickey).\nfatal: Could not read from remote repository.';
  const outputs = { idle: '$ ', waiting: '$ git push\n', done: '$ git push\nTo github.com:you/project.git\n   3f1c2ab..9d04e71  main -> main\n$ ', denied: `$ git push\n${denied}\n$ ` };
  let plugged = true, output = 'idle';
  const scenes = [...document.querySelectorAll('.scene')];
  const draw = () => {
    const mood = !plugged ? 'missing' : output === 'waiting' ? 'touch' : 'ready';
    const [title, text] = {
      ready: ['All good!', 'Your YubiKey is ready for SSH.'],
      touch: ['Git wants to sign in to github.com', 'On Windows, as user git'],
      missing: ['Where is my hat?', 'The YubiKey is not plugged in. SSH logins will fail until it is back.'],
    }[mood];
    const pin = mood === 'touch' ? `<div class="field">PIN of your YubiKey<span aria-label="Sample, nothing can be typed here">••••••</span></div>
      <p class="hint">You did not start this? Then press Cancel.</p>
      <div class="act"><button type="button" data-answer="denied">Cancel</button><button type="button" class="ok" data-answer="done">OK</button></div>` : '';
    for (const scene of scenes) scene.innerHTML = `<div class="terminal">${outputs[output]}</div>
      <div class="window"><div class="who"><img src="${files}blimko-${mood}.svg" alt=""><div><h3>${title}</h3><p>${text}</p></div></div>${pin}</div>
      <div class="bar"><i></i><i></i><img src="${files}tray-${mood}.svg" alt="Blimko tray icon"><span>14:42</span></div>`;
    $('key').textContent = plugged ? $('key').dataset.out : $('key').dataset.in;
  };
  const push = () => { output = plugged ? 'waiting' : 'denied'; draw(); };
  // Runs once by itself, to show the PIN window.
  const intro = setTimeout(push, 1300);
  document.addEventListener('click', event => {
    const button = event.target.closest('button');
    if (!button) return;
    clearTimeout(intro);
    if (button.id === 'push') return push();
    if (button.id === 'key') { plugged = !plugged; output = output === 'waiting' ? 'denied' : 'idle'; }
    else output = button.dataset.answer;
    draw();
    if (button.dataset.answer) $('push').focus({ preventScroll: true });
  });
  draw();
}
