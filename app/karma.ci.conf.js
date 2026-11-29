// Karma config for CI only: `npm run test:ci` (ng test --configuration=ci).
// Local `ng test` does not use this file.
//
// ChromeHeadlessCI adds --no-sandbox because Chrome's sandbox cannot start
// on GitHub's Ubuntu runners.
module.exports = function (config) {
  config.set({
    basePath: '',
    frameworks: ['jasmine'],
    plugins: [
      require('karma-jasmine'),
      require('karma-chrome-launcher')
    ],
    reporters: ['dots'],
    customLaunchers: {
      ChromeHeadlessCI: {
        base: 'ChromeHeadless',
        flags: ['--no-sandbox', '--disable-gpu']
      }
    },
    browsers: ['ChromeHeadlessCI'],
    singleRun: true,
    autoWatch: false,
    restartOnFileChange: false
  });
};
