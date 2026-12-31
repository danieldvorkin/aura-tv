## Summary
Provide a concise summary of what this pull request changes and why.

Closes #(issue number, if applicable)

## Type of Change
- [ ] Bug fix (non-breaking change fixing an issue)
- [ ] New feature or streaming service
- [ ] UI / Liquid Glass design polish
- [ ] Documentation update
- [ ] Build / CI / maintenance

## Verification Checklist
- [ ] Frontend builds cleanly (`cd frontend && npm run build`) with zero TypeScript errors
- [ ] WPF host compiles cleanly (`dotnet build host/AuraTV.csproj -c Release`)
- [ ] Tested in both fullscreen and windowed modes (and multi-monitor / HDMI if applicable)
- [ ] Keyboard, mouse, and Xbox/XInput controller focus navigation remain intact (if touching UI)
- [ ] Preserves PlayReady SL3000 Client Hints, `WS_EX_NOACTIVATE` focus safety, and app-only audio routing
- [ ] No hardcoded personal paths, secrets, `settings.json`, `WebView2Profile/`, or compiled binaries included

## Screenshots / Notes (If Applicable)
Attach before/after screenshots for visual changes or notes for reviewers.
