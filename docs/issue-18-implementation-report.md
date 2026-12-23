# Issue 18 implementation report

The folder pane context menu provides Copy path and Copy relative path for selected files and folders. Paths are copied as plain text; multiple selected paths are separated by newlines. Relative paths are calculated from the current folder, including for results in nested folders. The actions are disabled without a selection and report clipboard errors in the pane status.

Headless folder pane tests check both actions, their disabled state, file and folder selections, multiple paths, a nested relative path, and opening the menu by right-clicking in all three views.
