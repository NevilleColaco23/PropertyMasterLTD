// This file can be replaced during build by using the `fileReplacements` array.
// `ng build --prod` replaces `environment.ts` with `environment.prod.ts`.
// The list of file replacements can be found in `angular.json`.

const apiPort = '5000';
const apiVersion = 'v1';

export const environment = {
  production: false,
  apiUrl: `http://localhost:${apiPort}/api/${apiVersion}`,

  // Cloudinary Configuration
  // TODO: Replace these with your actual Cloudinary credentials
  cloudinary: {
    cloudName: 'dsgimrtxr',
    uploadPreset: 'propertymaster',  //Settings > Upload > Upload presets (unsigned)
    apiKey: '',  // Optional: Only needed for authenticated requests
  },

  // Prefills the sign-up and login forms. Fill in locally if you like, but never commit real values
  testData: {
    signup: {
      username: '',
      email: '',
      password: '',
      confirmPassword: '',
      phone: '',
      propertyCode: ''
    },
    login: {
      email: '',
      password: ''
    }
  }
};

/*
 * For easier debugging in development mode, you can import the following file
 * to ignore zone related error stack frames such as `zone.run`, `zoneDelegate.invokeTask`.
 *
 * This import should be commented out in production mode because it will have a negative impact
 * on performance if an error is thrown.
 */
// import 'zone.js/plugins/zone-error';  // Included with Angular CLI.
