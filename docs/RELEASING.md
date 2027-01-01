# Releasing

## Before every release

1. Set the same version in `About/About.xml` (`modVersion`) and `Source/NetworkedStockpiles.csproj` (`Version`).
2. Add the changes to `CHANGELOG.md`.
3. Commit, then run `./package.sh`.
4. Run the tests with `dev/run-spike.sh`.
5. Check that `dist/NetworkedStockpiles` holds only `About`, `1.7` and `LICENSE`.

Never change the package ID after the first upload. Saves and other mods refer to it.

## Upload to the Steam Workshop

Always upload the `dist` copy. RimWorld uploads everything in the mod's folder, so uploading this repository directly would include `.git` and the build files.

1. Link or copy `dist/NetworkedStockpiles` into RimWorld's `Mods` folder.
2. Start RimWorld through Steam and turn on **development mode**.
3. Open **Mods**, select **Networked Stockpiles**, click **Advanced...** and choose **Upload to Steam Workshop**. For later versions it says **Update on Steam Workshop**.
4. Turn off **Build asset pack**, so that the tested files are uploaded as they are.
5. Confirm, and wait for the message *Successfully uploaded*.

RimWorld sends the title, the preview picture and the version tag every time. It sends the description **only on the first upload**. Change it on the Workshop page after that.

## After the first upload

1. RimWorld writes the Workshop ID to `dist/NetworkedStockpiles/About/PublishedFileId.txt`. Run `./package.sh`, which copies it to `About/`, and commit it. Without it, the next upload would create a second Workshop item.
2. On the Workshop page:
   - add the pictures in `docs/images`, and preferably some of a real colony
   - add Harmony under **Required items**
   - set the visibility to **Public** when it looks right
3. Tag the release: for version 1.0.2, run `git tag v1.0.2`, then `git push origin v1.0.2`.
4. Add the Workshop link to `README.md`.
