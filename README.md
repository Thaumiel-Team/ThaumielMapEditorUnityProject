# ThaumielMapEditorUnityProject

A visual map editor and schematic builder for Unity. This tool allows you to build custom map schematics visually in the Unity Editor and export them for use in your SCP: SL server.

<div align="center">

**This project is supported by GitBook**

<a href="https://gitbook.com/docs/account-management/plans/community">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://gitbook.gitbook.io/brand-assets/~gitbook/image?url=https%3A%2F%2F1172530391-files.gitbook.io%2F%7E%2Ffiles%2Fv0%2Fb%2Fgitbook-x-prod.appspot.com%2Fo%2Fspaces%252FsdSkN433H8T8xAiH8slE%252Fuploads%252Fn1gUNvnuFiwfifmZt2Zh%252FGitBook-dark.png%3Falt%3Dmedia%26token%3D8dce21ed-4d59-48de-8320-d04f973c950d&width=376&dpr=2&quality=100&sign=5d10dcde&sv=2">
    <source media="(prefers-color-scheme: light)" srcset="https://gitbook.gitbook.io/brand-assets/~gitbook/image?url=https%3A%2F%2F1172530391-files.gitbook.io%2F%7E%2Ffiles%2Fv0%2Fb%2Fgitbook-x-prod.appspot.com%2Fo%2Fspaces%252FsdSkN433H8T8xAiH8slE%252Fuploads%252FRpQJNGn3nbpFsn3pmrHT%252FGitBook-light.png%3Falt%3Dmedia%26token%3D31e3f942-da18-4d49-aac5-b87f3ac2ba4a&width=376&dpr=2&quality=100&sign=e4a2cb46&sv=2">
    <img alt="GitBook Logo" width="250" src="https://gitbook.gitbook.io/brand-assets/~gitbook/image?url=https%3A%2F%2F1172530391-files.gitbook.io%2F%7E%2Ffiles%2Fv0%2Fb%2Fgitbook-x-prod.appspot.com%2Fo%2Fspaces%252FsdSkN433H8T8xAiH8slE%252Fuploads%252FRpQJNGn3nbpFsn3pmrHT%252FGitBook-light.png%3Falt%3Dmedia%26token%3D31e3f942-da18-4d49-aac5-b87f3ac2ba4a&width=376&dpr=2&quality=100&sign=e4a2cb46&sv=2">
  </picture>
</a>

</div>

## Installation

1. Download and install [Unity Hub](https://unity.com/download) - (https://unity.com/download).
2. Install **Unity 6000.4.0f1** via Unity Hub.
3. Download this repository: click the green **Code** button at the top of the page, then select **Download ZIP**.
4. Unzip the downloaded folder to a location of your choice.
5. Open Unity Hub, click **Add**, and select the unzipped folder to import the project.

## Configuration

Before exporting your first schematic, you can configure your builder settings directly inside the Unity Editor.

1. On the top toolbar in Unity, navigate to **SchematicManager > Builder Config**.
2. A configuration window will appear with the following options:
   * **Export Path:** Choose where your files will be saved. By default, this will create a folder at `Desktop\ThaumielMapEditor`.
   * **Compress Export:** Check this box to automatically zip your compiled schematics.
   * **Open Export:** Check this box to automatically open the folder in your file explorer once the build is complete.
3. **PMER Users:** If you have an old PMER JSON config, you can click **Import PMER Settings** to automatically transfer your old settings over.
4. Click **Save Config** when you are done.

## Creating Your First Schematic

1. Use the prefabs in `Assets/Parts/...` to add objects to the scene.
2. Make sure all your objects are grouped under an object with the `Builder` script in the hierarchy.

## Compiling and Exporting

Once your map is complete and ready to go:

1. Go to **SchematicManager > Compile** or press **Ctrl + Shift + D**.
2. The editor will parse your scene and generate the schematic files.
3. If you left the settings at default, your new schematic will be waiting for you in the `ThaumielMapEditor` folder on your desktop!
4. To import the new schematic into your SCPSL server put the exported yml file in the **LabApi/configs/Thaumiel/Schematics**

## Decompiling Existing Schematics

Need to edit an already compiled schematic? You can easily decompile existing `.yml` files back into a Unity scene!

1. Go to **SchematicManager > Decompile Schematic** or press **Ctrl + Shift + E**.
2. A file explorer window will pop up. Select the `.yml` schematic file you want to edit.
3. The editor will automatically reconstruct the map in your scene, complete with all objects, doors, lockers, and specific tools.
4. The newly generated root object will automatically have the `Builder` script attached, so it is immediately ready to be edited and re-compiled!

## Community & Support

Need help, want to share your creations, or looking to report a bug? Join our community!
* **Discord:** [ThaumielMapEditor](https://discord.gg/N8qrNHf4s9) - (https://discord.gg/N8qrNHf4s9)
- **Docs** [Gitbook]https://thaumiel.gitbook.io/tme-docs/
