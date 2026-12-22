# FlowDesk — Known Limitations

- Triggers work only while FlowDesk is running (window or tray).
- Mouse actions use screen coordinates; they do not recognise buttons or images.
- Windows blocks simulated input into programs that run as administrator, unless FlowDesk does too. FlowDesk does not ask for that.
- A dry run cannot know the output of scripts or files that would be created; such values are shown as unknown and the preview follows the `out` branch.
- One workflow runs one step at a time; parallel branches are not supported.
- Approval protects against mistakes and imported files, not against malware already running as the same user.
- Windows only. The executable is unsigned, so SmartScreen may warn.
