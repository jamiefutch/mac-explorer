# Issue 68: Thumbnails in the background — Implementation Report

- `ThumbnailService` decodes pictures with three background workers, at no more than 184 × 176 pixels (twice the display size). A 4000 × 3000 picture becomes 184 × 138, about 0.1 MB instead of 48 MB.
- The cache holds up to 64 MB. The least recently used pictures are removed first, but never one that is on screen.
- The path, modified date and size identify a thumbnail, so an edited picture gets a new one.
- `ThumbnailImage` shows the file icon until the thumbnail is ready, and for damaged files. It cancels waiting work when the item leaves the screen or the folder is closed.
- Cloud files that are not downloaded keep their icon, because reading them would start a download.
- File types are unchanged: jpg, png, gif and bmp.

`ThumbnailServiceTests` covers size, caching, the limit, cancelling and a damaged file. The decoded size was checked with the real renderer, because the test renderer ignores it. Scrolling through 500 real photos and the cloud check were not tested.
